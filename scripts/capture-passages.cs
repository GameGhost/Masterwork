#:project ../src/Masterwork.Authoring
#:project ../src/Masterwork.App.Shared
#:package Microsoft.Playwright
#:property TargetFramework=net10.0
#:property PublishAot=false

// Opens the passages a module lists in its *.mwcaptures.yaml in the real web app, and saves screenshots
// of them with one page to look through. See docs/passage-captures.md.
//
// Every passage is opened as a player would resume it: the module is packed from its source and uploaded
// on Manage Modules, and a save that has just reached the passage is put in the browser's storage and
// resumed on Continue.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Masterwork.App.Shared.Services;
using Masterwork.Authoring;
using Masterwork.Authoring.Captures;
using Masterwork.ModuleFormat;
using Microsoft.JSInterop;
using Microsoft.Playwright;

const string Usage = """
    dotnet run scripts/capture-passages.cs -- <module-directory> [asset-pack-directory ...] [--out <directory>] [--browser <channel>]
        Captures the passages the module lists in its *.mwcaptures.yaml, in every locale and at each size.
        Pass the asset packs it depends on.
        --out      Where to write (default: artifacts/captures/<module id> in this repo, which git ignores)
        --browser  The installed browser to use: msedge (default) or chrome
        Exit 0 everything was captured, 1 a capture failed twice, 2 bad arguments or unreadable input.
    """;

Size[] sizes =
[
    new("phone", "Phone", 390, 844, Scale: 2, IsMobile: true),
    new("desktop", "Desktop", 1280, 720, Scale: 1, IsMobile: false),
];

var directories = new List<string>();
string? output = null;
var channel = "msedge";
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--out" when i + 1 < args.Length:
            output = args[++i];
            break;
        case "--browser" when i + 1 < args.Length:
            channel = args[++i];
            break;
        case var option when option.StartsWith("--", StringComparison.Ordinal):
            return Fail($"Unknown option, or one without its value: {option}\n{Usage}");
        case var directory:
            directories.Add(directory);
            break;
    }
}

if (directories.Count == 0)
{
    return Fail(Usage);
}

ModuleSource module;
ModuleManifest manifest;
IReadOnlyList<PassageCapture> captures;
byte[] package;
try
{
    module = ModuleSource.Load(directories[0]);
    manifest = new ManifestParser().Parse(module.Files["manifest.yaml"].Text);
    captures = PassageCaptures.Of(module, directories.Skip(1).Select(ModuleSource.Load).ToList());
    package = ModulePackage.WriteStandaloneToBytes(directories[0], directories.Skip(1).ToList());
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or MwsParseException)
{
    return Fail(ex.Message);
}

if (captures.Count == 0)
{
    return Fail($"{module.Id} lists no passages to capture: it has no *{ModulePackage.CaptureListExtension} with any.");
}

var repoRoot = Path.GetDirectoryName(Path.GetDirectoryName(ScriptPath()))!;
output = Path.GetFullPath(output ?? Path.Combine(repoRoot, "artifacts", "captures", module.Id));
Directory.CreateDirectory(output);

var clock = Stopwatch.StartNew();

// What each capture gave at each size: its images, or why there are none.
var shots = new ConcurrentDictionary<(int Capture, string Size), Shot>();
using (var app = await WebApp.StartAsync(Path.Combine(repoRoot, "src", "Masterwork.App.Web")))
{
    using var playwright = await Playwright.CreateAsync();
    Console.WriteLine($"{clock.Elapsed.TotalSeconds,5:0.0}s app running");
    await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = channel });
    await Task.WhenAll(sizes.Select(size => CaptureAllAsync(browser, app.Url, size)));
}

var page = Path.Combine(output, "index.html");
File.WriteAllText(page, Page());

var failed = shots.Where(s => s.Value.Error is not null).OrderBy(s => s.Key).ToList();
foreach (var ((index, size), shot) in failed)
{
    Console.WriteLine($"FAILED {captures[index].Name} ({captures[index].Start}), {captures[index].Locale}, {size}: {shot.Error}");
}

Console.WriteLine($"{module.Id}: {shots.Count - failed.Count} of {shots.Count} captured.");
Console.WriteLine(page);
return failed.Count > 0 ? 1 : 0;

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 2;
}

static string ScriptPath([CallerFilePath] string path = "") => path;

// ── In the browser ───────────────────────────────────────────────────────────

async Task CaptureAllAsync(IBrowser browser, string url, Size size)
{
    await using var context = await browser.NewContextAsync(new()
    {
        BaseURL = url,
        ViewportSize = new() { Width = size.Width, Height = size.Height },
        DeviceScaleFactor = size.Scale,
        IsMobile = size.IsMobile,
        HasTouch = size.IsMobile,
        ServiceWorkers = ServiceWorkerPolicy.Block,
    });
    var tab = await context.NewPageAsync();
    try
    {
        await InstallAsync(tab);
    }
    catch (Exception ex) when (ex is CaptureException or PlaywrightException or TimeoutException)
    {
        foreach (var (i, _) in captures.Index())
        {
            shots[(i, size.Id)] = new Shot([], $"The module wasn't installed: {ex.Message}");
        }

        return;
    }

    Console.WriteLine($"{clock.Elapsed.TotalSeconds,5:0.0}s installed {size.Id}");

    // The language the app is running in, or null when it has to be loaded again: starting it takes far
    // longer than anything else here, so that's done once per locale.
    string? running = null;
    var tabFailed = false;
    foreach (var (i, capture) in captures.Index().OrderBy(c => c.Item.Locale, StringComparer.Ordinal))
    {
        var shot = await CaptureAsync(i, capture);
        if (shot.Error is not null && capture.Save is not null)
        {
            Console.WriteLine($"{clock.Elapsed.TotalSeconds,5:0.0}s retrying {size.Id,-8} {capture.Locale,-6} {capture.Name}: {shot.Error}");
            shot = await CaptureAsync(i, capture);
        }

        shots[(i, size.Id)] = shot;
        Console.WriteLine($"{clock.Elapsed.TotalSeconds,5:0.0}s {(shot.Error is null ? "captured" : "FAILED  ")} {size.Id,-8} {capture.Locale,-6} {capture.Name}");
    }

    async Task<Shot> CaptureAsync(int i, PassageCapture capture)
    {
        if (capture.Save is null)
        {
            return new Shot([], capture.Error);
        }

        try
        {
            if (tabFailed)
            {
                // Whatever went wrong stays behind with its tab.
                await tab.CloseAsync();
                tab = await context.NewPageAsync();
                tabFailed = false;
            }

            var isRunning = running == capture.Locale;
            running = null;
            await OpenAsync(tab, capture, isRunning);
            var name = $"{i / LocaleCount() + 1:00}-{Regex.Replace(capture.Start, @"[^\w-]", "_")}.{capture.Locale}.{size.Id}";
            var shot = new Shot(await ScreenshotsAsync(tab, name), null);
            running = capture.Locale;
            return shot;
        }
        catch (Exception ex) when (ex is CaptureException or PlaywrightException or TimeoutException)
        {
            tabFailed = true;
            return new Shot([], ex.Message);
        }
    }
}

async Task InstallAsync(IPage tab)
{
    await tab.GotoAsync("/modules/manage");
    await tab.Locator("#mws-upload-input").SetInputFilesAsync(new FilePayload { Name = $"{module.Id}.mwm", MimeType = "application/zip", Buffer = package });

    // The package isn't signed, so the app asks first.
    var prompt = tab.Locator(".mws-dialog .style-btn-green");
    await prompt.ClickAsync();
    await prompt.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
    var installed = tab.Locator(".mws-module-row");
    var refused = tab.Locator(".mws-version-warning, .mws-dialog");
    await installed.Or(refused).First.WaitForAsync(new() { Timeout = 120_000 });
    if (await installed.CountAsync() == 0)
    {
        throw new CaptureException(await refused.First.InnerTextAsync());
    }
}

async Task OpenAsync(IPage tab, PassageCapture capture, bool isRunning)
{
    if (isRunning)
    {
        // Leaves the last capture as a player does: the app asks before leaving a game, then shows the main menu.
        await tab.EvaluateAsync("Blazor.navigateTo('/continue')");
        await tab.Locator(".mws-dialog .mws-quit-button").ClickAsync();
        await tab.Locator(".mws-main-menu").WaitForAsync();
    }
    else
    {
        // A file of the site's, so that its storage can be written with no app running to write there too.
        await tab.GotoAsync("/_content/theme/theme.css");
    }

    // Through the app's own stores, starting empty: an earlier capture's autosave would be newer than this
    // save, and the app would ask about it. Not through Import on Continue, which does nothing until the page
    // has read the installed modules, and the page shows no sign of when it has.
    await tab.EvaluateAsync("localStorage.clear()");
    var storage = new TabStorage(tab);
    await new LocalStorageAppSettingsStore(storage).SaveAsync(AppSettings.Default with
    {
        UiLocale = AppUiCultures.Supported.Any(c => c.Code == capture.Locale) ? capture.Locale : AppUiCultures.Default,
    });
    await new LocalStorageSaveStore(storage).SaveAsync(
        new SaveEntry(SaveIds.NewNamedSave(), module.Id, manifest.Version, IsAutosave: false, capture.Name, LastStateLabel: null,
            DateTimeOffset.UtcNow, capture.Locale, AppVersion: AppVersion.Display),
        JsonSerializer.Serialize(capture.Save));

    if (isRunning)
    {
        await tab.EvaluateAsync("Blazor.navigateTo('/continue')");
    }
    else
    {
        await tab.GotoAsync("/continue");
    }

    var problem = tab.Locator(".mws-version-warning, .mws-dialog, #blazor-error-ui:visible").First;
    var resume = tab.Locator(".mws-save-row .style-btn-green");
    await FirstOfAsync(resume.And(tab.Locator(":enabled")), problem);
    await resume.ClickAsync();
    await FirstOfAsync(tab.Locator(".mws-passage"), problem);
    if (capture.PopupToOpen is { } popup)
    {
        await tab.Locator(".mws-popup-trigger").Filter(new() { HasTextRegex = new Regex($@"^\s*{Regex.Escape(popup.Label)}\s*$") }).Nth(popup.Index).ClickAsync();
    }

    if (capture.ShowsPopup)
    {
        await FirstOfAsync(tab.Locator(".mws-popup-overlay").First, problem);
    }

    // An asset pack's images are fetched as they're shown. Until one arrives, or if it never does, the app
    // shows a placeholder.
    var missing = tab.Locator(".mws-image-missing");
    try
    {
        await Assertions.Expect(missing).ToHaveCountAsync(0, new() { Timeout = 10_000 });
    }
    catch (PlaywrightException)
    {
        var names = await missing.EvaluateAllAsync<string[]>("all => all.map(e => `image ${e.title}`)");
        throw new CaptureException($"Didn't load: {string.Join(", ", names.Distinct())}");
    }

    // Whatever is under the pointer after the last click would show as hovered.
    await tab.Mouse.MoveAsync(0, 0);
    var notLoaded = await tab.EvaluateAsync<string[]>("""
        async () => {
            await document.fonts.ready;
            await Promise.all([...document.images].map(i => i.decode().catch(() => {})));
            return [
                ...[...document.images].filter(i => i.naturalWidth === 0).map(i => `image ${i.alt || i.src}`),
                ...[...document.fonts].filter(f => f.status === "error").map(f => `font ${f.family} ${f.weight} ${f.style}`),
            ];
        }
        """);
    if (await problem.IsVisibleAsync())
    {
        throw new CaptureException(await problem.InnerTextAsync());
    }

    if (notLoaded.Length > 0)
    {
        throw new CaptureException($"Didn't load: {string.Join(", ", notLoaded.Distinct())}");
    }
}

async Task FirstOfAsync(ILocator expected, ILocator problem)
{
    await expected.Or(problem).First.WaitForAsync();
    if (await problem.IsVisibleAsync())
    {
        throw new CaptureException(await problem.InnerTextAsync());
    }
}

// The app scrolls a passage or popup inside its frame, so a long one takes several images.
async Task<IReadOnlyList<string>> ScreenshotsAsync(IPage tab, string name)
{
    var files = new List<string>();
    do
    {
        var file = $"{name}{(files.Count == 0 ? "" : $".{files.Count + 1}")}.jpg";
        await tab.ScreenshotAsync(new()
        {
            Path = Path.Combine(output, file), Type = ScreenshotType.Jpeg, Quality = 85, Animations = ScreenshotAnimations.Disabled,
        });
        files.Add(file);
    }
    while (await tab.EvaluateAsync<bool>("""
        () => {
            const root = [...document.querySelectorAll('.mws-popup-overlay')].pop() ?? document.querySelector('.mws-passage');
            const scroller = [document.scrollingElement, root, ...root.querySelectorAll('*')].find(e =>
                e.scrollHeight > e.clientHeight + 1 && (e === document.scrollingElement || /auto|scroll/.test(getComputedStyle(e).overflowY)));
            if (!scroller) return false;
            const before = scroller.scrollTop;
            scroller.scrollTo({ top: before + scroller.clientHeight * 0.85, behavior: 'instant' });
            return scroller.scrollTop > before + 1;
        }
        """));
    return files;
}

// ── The page ─────────────────────────────────────────────────────────────────

int LocaleCount() => captures.Select(c => c.Locale).Distinct().Count();

string Page()
{
    var html = new StringBuilder();
    var title = Encode($"{manifest.Title} {manifest.Version}");
    html.Append($$"""
        <!DOCTYPE html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Captures: {{title}}</title>
        <style>
        :root { color-scheme: light dark; }
        body { font: 16px/1.5 system-ui, sans-serif; margin: 1.5rem; }
        section { border-top: 1px solid #8886; margin-top: 2rem; padding-top: 1rem; }
        h2 { margin: 0; }
        .size { display: flex; gap: 1rem; margin-top: 1rem; align-items: flex-start; }
        figure { margin: 0; flex: 1 1 0; min-width: 0; }
        .phone figure { flex: 0 1 24rem; }
        figure img { display: block; width: 100%; height: auto; margin-top: .5rem; }
        .failed { color: #c22; white-space: pre-wrap; overflow-wrap: anywhere; }
        </style>
        </head>
        <body>
        <h1>Captures: {{title}}</h1>
        <p>{{Encode(module.Id)}}, {{DateTime.Now:yyyy-MM-dd HH:mm}}. An image opens at full size.</p>
        <ol>

        """);
    var passages = captures.Index().GroupBy(c => c.Index / LocaleCount()).ToList();
    foreach (var passage in passages)
    {
        var failed = passage.Any(c => sizes.Any(s => shots[(c.Index, s.Id)].Error is not null));
        html.Append($"<li><a href=\"#c{passage.Key}\">{Encode(passage.First().Item.Name)}</a>{(failed ? " <span class=\"failed\">failed</span>" : "")}</li>\n");
    }

    html.Append("</ol>\n");
    foreach (var passage in passages)
    {
        var first = passage.First().Item;
        html.Append($"<section id=\"c{passage.Key}\">\n<h2>{Encode(first.Name)}</h2>\n<code>{Encode(first.Start)}</code>\n");
        foreach (var size in sizes)
        {
            html.Append($"<div class=\"size {size.Id}\">\n");
            foreach (var (index, capture) in passage)
            {
                var shot = shots[(index, size.Id)];
                html.Append($"<figure><figcaption>{size.Label} {size.Width}×{size.Height}, {Encode(capture.Locale)}</figcaption>\n");
                if (shot.Error is not null)
                {
                    html.Append($"<p class=\"failed\">Failed: {Encode(shot.Error)}</p>\n");
                }

                foreach (var file in shot.Files)
                {
                    html.Append($"<a href=\"{Uri.EscapeDataString(file)}\"><img src=\"{Uri.EscapeDataString(file)}\" loading=\"lazy\" alt=\"{Encode($"{capture.Name}, {capture.Locale}, {size.Label}")}\"></a>\n");
                }

                html.Append("</figure>\n");
            }

            html.Append("</div>\n");
        }

        html.Append("</section>\n");
    }

    return html.Append("</body>\n</html>\n").ToString();
}

static string Encode(string? text) => WebUtility.HtmlEncode(text ?? "");

// ── Types ────────────────────────────────────────────────────────────────────

/// <summary>A screen to capture at, in CSS pixels.</summary>
sealed record Size(string Id, string Label, int Width, int Height, float Scale, bool IsMobile);

/// <summary>The images of one capture, top to bottom, or why it failed.</summary>
sealed record Shot(IReadOnlyList<string> Files, string? Error);

/// <summary>The app didn't install the module or open a passage; the message is what it showed.</summary>
sealed class CaptureException(string message) : Exception(message);

/// <summary>A tab's local storage, for the app's own stores to write to.</summary>
sealed class TabStorage(IPage tab) : IJSRuntime
{
    public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => identifier is "localStorage.getItem" or "localStorage.setItem"
        ? await tab.EvaluateAsync<TValue>($"args => {identifier}(...args)", args)
        : throw new NotSupportedException(identifier);

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
}

/// <summary>The web app, running from source on a free local port until disposed.</summary>
sealed class WebApp : IDisposable
{
    private readonly Process _process;
    private readonly StringBuilder _log = new();

    public string Url { get; }

    private WebApp(string project)
    {
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
        }

        var start = new ProcessStartInfo("dotnet", ["run", "--project", project, "--no-launch-profile", "--", "--urls", Url])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        // Manage Modules looks for voice packs in the catalog. Nothing is published there, so it finds none.
        start.Environment["Content__CatalogUrl"] = Url + "/no-catalog.json";
        start.Environment["Content__PackageBaseUrl"] = Url + "/no-packages";
        _process = new Process { StartInfo = start };
        _process.OutputDataReceived += Log;
        _process.ErrorDataReceived += Log;
        _process.Start();
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    public static async Task<WebApp> StartAsync(string project)
    {
        Console.WriteLine("Building and starting the web app...");
        var app = new WebApp(project);
        using var http = new HttpClient();
        var waited = Stopwatch.StartNew();
        while (!app._process.HasExited && waited.Elapsed < TimeSpan.FromMinutes(5))
        {
            try
            {
                using var response = await http.GetAsync(app.Url);
                if (response.IsSuccessStatusCode)
                {
                    return app;
                }
            }
            catch (HttpRequestException)
            {
                // Not listening yet.
            }

            await Task.Delay(500);
        }

        app.Dispose();
        throw new InvalidOperationException($"The web app didn't start:\n{app._log}");
    }

    private void Log(object sender, DataReceivedEventArgs line)
    {
        lock (_log)
        {
            _log.AppendLine(line.Data);
        }
    }

    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
        }

        _process.Dispose();
    }
}
