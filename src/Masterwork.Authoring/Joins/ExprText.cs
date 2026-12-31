using System.Text;
using Masterwork.Engine.Expressions;

namespace Masterwork.Authoring.Joins;

/// <summary>An expression as one spelling, to tell whether two are the same, and what it reads.</summary>
/// <param name="Text">The expression, spelled the same way however it was written.</param>
/// <param name="Names">The variables it reads.</param>
/// <param name="Draws">Whether it draws at random, so that evaluating it twice can give two values.</param>
internal sealed record ExprText(string Text, IReadOnlySet<string> Names, bool Draws)
{
    public static ExprText Of(Expr expression)
    {
        var writer = new Writer();
        writer.Write(expression);
        return new ExprText(writer.Text.ToString(), writer.Names, writer.Draws);
    }

    private sealed class Writer
    {
        private static readonly ExpressionEvaluator Expressions = new();

        public StringBuilder Text { get; } = new();

        public HashSet<string> Names { get; } = new(StringComparer.Ordinal);

        public bool Draws { get; private set; }

        public void Write(Expr? expression)
        {
            switch (expression)
            {
                case null:
                    break;
                case Expr.IntLiteral number:
                    Text.Append(number.Value);
                    break;
                case Expr.BoolLiteral flag:
                    Text.Append(flag.Value ? "true" : "false");
                    break;
                case Expr.StringLiteral literal:
                    Text.Append('"').Append(literal.Value.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"');
                    foreach (var placeholder in TemplatePlaceholders.Find(literal.Value).Where(p => !p.IsIcon))
                    {
                        try
                        {
                            var inner = Of(Expressions.GetOrParse(placeholder.Content));
                            Names.UnionWith(inner.Names);
                            Draws |= inner.Draws;
                        }
                        catch (ExprParseException)
                        {
                            // undeclared-variable reports it.
                        }
                    }

                    break;
                case Expr.VarRef variable:
                    Names.Add(variable.Name);
                    Text.Append(variable.Name);
                    break;
                case Expr.PropertyAccess access:
                    Write(access.Target);
                    Text.Append('.').Append(access.Property);
                    break;
                case Expr.TextMapRead read:
                    Text.Append(read.Name);
                    WriteAll("[[", "", "]]", [read.Key]);
                    break;
                case Expr.IndexAccess { Arg: IndexArg.Single single } access:
                    Write(access.Target);
                    Text.Append(single.FromEnd ? "[^" : "[");
                    Write(single.Value);
                    Text.Append(']');
                    break;
                case Expr.IndexAccess { Arg: IndexArg.Range range } access:
                    Write(access.Target);
                    Text.Append(range.StartFromEnd ? "[^" : "[");
                    Write(range.Start);
                    Text.Append(range.EndFromEnd ? "..^" : "..");
                    Write(range.End);
                    Text.Append(']');
                    break;
                case Expr.Unary unary:
                    Text.Append(unary.Op);
                    Write(unary.Operand);
                    break;
                case Expr.Binary binary:
                    WriteAll("(", $" {binary.Op} ", ")", [binary.Left, binary.Right]);
                    break;
                case Expr.Ternary ternary:
                    WriteAll("(", " ?: ", ")", [ternary.Condition, ternary.WhenTrue, ternary.WhenFalse]);
                    break;
                case Expr.MethodCall call:
                    Draws |= call.Method == "shuffled";
                    Write(call.Target);
                    WriteAll($".{call.Method}(", ", ", ")", call.Args);
                    break;
                case Expr.FunctionCall call:
                    Draws |= call.Name == "rand_between";
                    WriteAll($"{call.Name}(", ", ", ")", call.Args);
                    break;
                case Expr.ArrayLiteral array:
                    WriteAll("[", ", ", "]", array.Elements.Select(e => e is ArrayElement.Spread spread ? spread.Value : ((ArrayElement.Item)e).Value));
                    break;
                case Expr.RecordLiteral record:
                    Text.Append(string.Join(",", record.Properties.Keys));
                    WriteAll("{", ", ", "}", record.Properties.Values);
                    break;
            }
        }

        private void WriteAll(string open, string separator, string close, IEnumerable<Expr> parts)
        {
            Text.Append(open);
            var first = true;
            foreach (var part in parts)
            {
                Text.Append(first ? "" : separator);
                first = false;
                Write(part);
            }

            Text.Append(close);
        }
    }
}
