using Celly.Ast;
using Celly.Checking;
using Celly.Extensions;
using Celly.Types;
using Celly.Values;
using Xunit;

namespace Celly.Tests.Stdlib;

public class MathLibraryTests
{
    private static readonly CelEnv Env = CelEnv.Create(new CelEnvSettings
    {
        Libraries = [MathLibrary.Instance],
        Declarations =
        [
            new VariableDecl("items", CelType.List(CelType.Int)),
            new VariableDecl("uints", CelType.List(CelType.Uint)),
            new VariableDecl("doubles", CelType.List(CelType.Double)),
            new VariableDecl("strs", CelType.List(CelType.String)),
            new VariableDecl("x", CelType.Int),
            new VariableDecl("u", CelType.Uint),
            new VariableDecl("d", CelType.Double),
            new VariableDecl("s", CelType.String),
            new VariableDecl("w", CelType.Opaque("wrapper", CelType.Int)),
            new VariableDecl("any", CelType.Dyn),
        ],
    });

    [Theory]
    [InlineData("math.greatest(items)", 9L)]
    [InlineData("math.least(items)", -2L)]
    [InlineData("math.greatest(items.filter(i, i < 9))", 4L)]
    [InlineData("math.greatest(x)", 4L)]
    [InlineData("math.least(x, 9, -2)", -2L)]
    [InlineData("math.greatest([x, 9, -2])", 9L)]
    public void ExtremaReturnTheNumericType(string expression, long expected)
    {
        var parsed = Env.Parse(expression);
        var ast = Assert.IsType<CelAbstractSyntax>(parsed.Ast);
        var check = Env.Check(ast);

        Assert.False(check.HasErrors, string.Join("\n", check.Issues));
        Assert.Equal(CelType.Int, check.TypeOf(ast.Expr));

        var bindings = new Dictionary<string, object?> { ["items"] = new long[] { 4, -2, 9 }, ["x"] = 4L };
        Assert.Equal(expected, Assert.IsType<IntValue>(Env.Compile(expression).Eval(bindings)).Value);
    }

    [Theory]
    [InlineData("math.greatest(u)", "uint")]
    [InlineData("math.least(uints)", "uint")]
    [InlineData("math.greatest(d)", "double")]
    [InlineData("math.least(doubles)", "double")]
    [InlineData("math.greatest(1u, 2u)", "uint")]
    [InlineData("math.greatest(1.5, 2.5)", "double")]
    // A nullable/wrapper argument is typed by its primitive, as in cel-go.
    [InlineData("math.greatest(w)", "int")]
    // dyn matches every overload, so the result stays dyn.
    [InlineData("math.greatest(any)", "dyn")]
    [InlineData("math.least(dyn(items))", "dyn")]
    [InlineData("math.greatest(1, 2.5, 3u)", "dyn")]
    public void ExtremaInferTheResultType(string expression, string expectedType)
    {
        var parsed = Env.Parse(expression);
        var ast = Assert.IsType<CelAbstractSyntax>(parsed.Ast);
        var check = Env.Check(ast);

        Assert.False(check.HasErrors, string.Join("\n", check.Issues));
        Assert.Equal(expectedType, check.TypeOf(ast.Expr).ToString());
    }

    // cel-go only declares math.@max/@min for numeric scalars and numeric lists, so anything else is
    // a type error rather than a runtime "no such overload".
    [Theory]
    [InlineData("math.greatest(s)")]
    [InlineData("math.least('a')")]
    [InlineData("math.greatest(true)")]
    [InlineData("math.greatest(strs)")]
    [InlineData("math.least(strs.map(v, v + 'x'))")]
    [InlineData("math.greatest(items.map(i, string(i)))")]
    [InlineData("math.greatest('a', 'b', 'c')")]
    [InlineData("math.greatest({'a': 1})")]
    [InlineData("math.greatest(optional.of(1))")]
    public void ExtremaRejectNonNumericArgumentsAtCheckTime(string expression)
    {
        var env = CelEnv.Create(new CelEnvSettings
        {
            Libraries = [MathLibrary.Instance, OptionalsLibrary.Instance],
            Declarations =
            [
                new VariableDecl("items", CelType.List(CelType.Int)),
                new VariableDecl("strs", CelType.List(CelType.String)),
                new VariableDecl("s", CelType.String),
            ],
        });
        var parsed = env.Parse(expression);
        Assert.True(env.Check(Assert.IsType<CelAbstractSyntax>(parsed.Ast)).HasErrors);
    }

    [Theory]
    [InlineData("math.greatest(dyn(items))", 9L)]
    [InlineData("math.least(dyn(items))", -2L)]
    [InlineData("math.least(dyn(x))", 4L)]
    [InlineData("math.greatest(any)", 4L)]
    public void ExtremaAcceptDynamicListsAndScalars(string expression, long expected)
    {
        var bindings = new Dictionary<string, object?>
        {
            ["items"] = new long[] { 4, -2, 9 }, ["x"] = 4L, ["any"] = 4L,
        };
        Assert.Equal(expected, Assert.IsType<IntValue>(Env.Compile(expression).Eval(bindings)).Value);
    }

    [Theory]
    [InlineData("math.greatest(items)", "math.@max|min requires a non-empty list")]
    [InlineData("math.greatest([items])", "no such overload")]
    [InlineData("math.least(dyn('invalid'))", "no such overload")]
    public void ExtremaRejectInvalidValues(string expression, string expected)
    {
        var bindings = new Dictionary<string, object?> { ["items"] = Array.Empty<long>() };
        Assert.Equal(expected, Assert.IsType<ErrorValue>(Env.Compile(expression).Eval(bindings)).Message);
    }
}
