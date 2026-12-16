using Celly.Checking;
using Celly.Extensions;
using Celly.Providers;
using Celly.Types;
using Celly.Values;
using Xunit;

namespace Celly.Tests.Checking;

public class CheckerTests
{
    private static CheckResult Check(string expression, CelEnvSettings? settings = null)
    {
        var env = CelEnv.Create(settings);
        var parsed = env.Parse(expression);
        Assert.NotNull(parsed.Ast);
        return env.Check(parsed.Ast!);
    }

    private static CelType TypeOf(string expression, CelEnvSettings? settings = null)
    {
        var env = CelEnv.Create(settings);
        var parsed = env.Parse(expression);
        Assert.NotNull(parsed.Ast);
        var result = env.Check(parsed.Ast!);
        Assert.False(result.HasErrors, string.Join("; ", result.Issues));
        return result.TypeOf(parsed.Ast!.Expr);
    }

    private static void AssertType(string expression, CelType expected, CelEnvSettings? settings = null) =>
        Assert.True(
            TypeSubstitution.StructuralEquals(expected, TypeOf(expression, settings)),
            $"expected {expected}, got {TypeOf(expression, settings)}");

    [Fact]
    public void Literals()
    {
        AssertType("1", CelType.Int);
        AssertType("1u", CelType.Uint);
        AssertType("1.5", CelType.Double);
        AssertType("'s'", CelType.String);
        AssertType("b's'", CelType.Bytes);
        AssertType("true", CelType.Bool);
        AssertType("null", CelType.Null);
    }

    [Fact]
    public void Operators()
    {
        AssertType("1 + 2", CelType.Int);
        AssertType("1u + 2u", CelType.Uint);
        AssertType("1.0 + 2.0", CelType.Double);
        AssertType("'a' + 'b'", CelType.String);
        AssertType("1 < 2", CelType.Bool);
        AssertType("1 == 2", CelType.Bool);
        AssertType("true && false", CelType.Bool);
        AssertType("true ? 1 : 2", CelType.Int);
        AssertType("-(1)", CelType.Int);
        AssertType("!true", CelType.Bool);
    }

    [Fact]
    public void Aggregates()
    {
        AssertType("[1, 2]", CelType.List(CelType.Int));
        AssertType("[]", CelType.List(CelType.Dyn));
        AssertType("[1, 'a']", CelType.List(CelType.Dyn));
        AssertType("{'k': 1}", CelType.Map(CelType.String, CelType.Int));
        AssertType("{}", CelType.Map(CelType.Dyn, CelType.Dyn));
        AssertType("[1, 2][0]", CelType.Int);
        AssertType("{'k': 1.5}['k']", CelType.Double);
        AssertType("size([1])", CelType.Int);
        AssertType("1 in [1]", CelType.Bool);
    }

    [Fact]
    public void EmptyListUnifiesThroughConcat() =>
        // [] gets a fresh type parameter that unifies with list(int) via add_list.
        AssertType("[] + [1, 2]", CelType.List(CelType.Int));

    [Fact]
    public void Comprehensions()
    {
        AssertType("[1, 2].all(x, x > 0)", CelType.Bool);
        AssertType("[1, 2].map(x, x * 2)", CelType.List(CelType.Int));
        AssertType("[1, 2].filter(x, x > 1)", CelType.List(CelType.Int));
        AssertType("[1, 2].exists_one(x, x == 1)", CelType.Bool);
        AssertType("{'a': 1}.all(k, k != '')", CelType.Bool);
        AssertType("[1.5].map(x, x)", CelType.List(CelType.Double));
    }

    [Fact]
    public void TypeValues()
    {
        AssertType("type(1)", new CelType(CelTypeKind.Type, "type", [CelType.Int]));
        AssertType("type(1) == int", CelType.Bool);
        AssertType("type(0.0) != type(0)", CelType.Bool); // differing type params still compare
        AssertType("dyn(1)", CelType.Dyn);
    }

    [Fact]
    public void DeclaredVariables()
    {
        var settings = new CelEnvSettings
        {
            Declarations = [new VariableDecl("x", CelType.Int), new VariableDecl("names", CelType.List(CelType.String))],
        };
        AssertType("x + 1", CelType.Int, settings);
        AssertType("names[0]", CelType.String, settings);
        AssertType("names.map(n, n + '!')", CelType.List(CelType.String), settings);
    }

    [Fact]
    public void ContainerResolution()
    {
        var settings = new CelEnvSettings
        {
            Container = "a.b",
            Declarations = [new VariableDecl("a.b.v", CelType.Int), new VariableDecl("v", CelType.String)],
        };
        AssertType("v", CelType.Int, settings); // a.b.v wins over v
        AssertType(".v", CelType.String, settings); // absolute
    }

    [Fact]
    public void ComprehensionVariablesShadowQualifiedNames()
    {
        var settings = new CelEnvSettings
        {
            Declarations = [new VariableDecl("y.z", CelType.String)],
        };
        // Inside the comprehension, y is the iteration variable — y.z selects its field.
        AssertType("[{'z': 0}].exists(y, y.z == 0)", CelType.Bool, settings);
    }

    [Fact]
    public void Errors()
    {
        Assert.True(Check("undeclared_var").HasErrors);
        Assert.True(Check("1 + 1.0").HasErrors);
        Assert.True(Check("1 + 'a'").HasErrors);
        Assert.True(Check("1 < 'a'").HasErrors);
        Assert.True(Check("'a'.startsWith(1)").HasErrors);
        Assert.True(Check("size(1)").HasErrors);
        Assert.True(Check("unknownFn(1)").HasErrors);
        Assert.False(Check("[].all(e, e > 0) && [].all(e, e != '')").HasErrors); // params independent per call
        Assert.True(Check("true ? 1 : 'a'").HasErrors); // ternary branches must unify
        Assert.False(Check("true ? 1 : dyn('a')").HasErrors); // dyn absorbs
    }

    [Fact]
    public void ErrorMessages()
    {
        var result = Check("missing_var");
        Assert.Contains("undeclared reference to 'missing_var'", result.Issues[0].Message);

        result = Check("1 + 1.0");
        Assert.Contains("found no matching overload for '_+_' applied to '(int, double)'", result.Issues[0].Message);
    }

    [Fact]
    public void StdlibSignatures()
    {
        AssertType("string(1)", CelType.String);
        AssertType("int('1')", CelType.Int);
        AssertType("duration('1h')", CelType.Duration);
        AssertType("timestamp('2009-02-13T23:31:30Z')", CelType.Timestamp);
        AssertType("timestamp('2009-02-13T23:31:30Z') - timestamp('2009-02-13T23:31:30Z')", CelType.Duration);
        AssertType("timestamp('2009-02-13T23:31:30Z').getFullYear()", CelType.Int);
        AssertType("duration('1h').getHours()", CelType.Int);
        AssertType("'abc'.matches('b')", CelType.Bool);
        AssertType("matches('abc', 'b')", CelType.Bool);
        AssertType("'abc'.size()", CelType.Int);
    }

    private static CelEnvSettings OptionalStructSettings() => new()
    {
        TypeProvider = new MsgProvider(),
        Declarations =
        [
            new VariableDecl("m", CelType.Struct("Msg")),
            new VariableDecl("d", CelType.Dyn),
        ],
        Libraries = [OptionalsLibrary.Instance],
    };

    private static void AssertCheckError(string expression, string expectedMessage, CelEnvSettings settings)
    {
        var result = Check(expression, settings);
        Assert.True(result.HasErrors, $"expected a check error for: {expression}");
        Assert.Contains(result.Issues, i => i.Message.Contains(expectedMessage, StringComparison.Ordinal));
    }

    // Issue #1: `.?` on a struct (and selection through an optional) must carry the field type.
    [Fact]
    public void OptionalFieldSelection_CarriesFieldType()
    {
        var s = OptionalStructSettings();
        AssertType("m.s", CelType.String, s);
        AssertType("m.?s", CelType.Optional(CelType.String), s);
        AssertType("m.?s.orValue('')", CelType.String, s);
        AssertType("m.?s.value()", CelType.String, s);
        AssertType("m.?inner.?x", CelType.Optional(CelType.String), s);
        AssertType("m.?inner.x", CelType.Optional(CelType.String), s);
        AssertType("m.?inner.?x.orValue('')", CelType.String, s);
        AssertType("optional.of(m).s", CelType.Optional(CelType.String), s);
        AssertType("{'a': 1}.?a", CelType.Optional(CelType.Int), s);
        AssertType("dyn(m).?s", CelType.Optional(CelType.Dyn), s);
        AssertType("d.?s", CelType.Optional(CelType.Dyn), s);
        AssertType("has(m.?inner.x)", CelType.Bool, s);
    }

    [Fact]
    public void OptionalFieldSelection_ReportsTypeErrors()
    {
        var s = OptionalStructSettings();
        AssertCheckError("m.?s.orValue('') > 5", "found no matching overload for '_>_' applied to '(string, int)'", s);
        AssertCheckError("m.?ts.orValue(0)", "found no matching overload for 'orValue'", s);
        AssertCheckError("m.?nope", "undefined field 'nope'", s);
        AssertCheckError("m.?inner.nope", "undefined field 'nope'", s);
        AssertCheckError("optional.of(1).x", "does not support field selection", s);
    }

    // Issue #1 (related): enabling optionals must not turn a plain index on dyn into an optional.
    [Fact]
    public void OptionalsLibrary_PlainIndexOnDynStaysDyn()
    {
        var s = OptionalStructSettings();
        AssertType("d['k'] == 'a'", CelType.Bool, s);
        AssertType("d['k']", CelType.Dyn, s);
        AssertType("d[0]", CelType.Dyn, s);
        AssertType("{'a': 1}['a']", CelType.Int, s);
        AssertType("[1, 2][0]", CelType.Int, s);
        AssertType("optional.of({'a': 1})['a']", CelType.Optional(CelType.Int), s);
        AssertType("optional.of([1, 2])[0]", CelType.Optional(CelType.Int), s);
        AssertType("{'a': 1}[?'a']", CelType.Optional(CelType.Int), s);
        AssertType("[1, 2][?0]", CelType.Optional(CelType.Int), s);
        AssertType("d[?'k']", CelType.Optional(CelType.Dyn), s);
        AssertType("optional.of(d)['k']", CelType.Optional(CelType.Dyn), s);
    }

    // Issue #2: `_[?_]` must only accept maps and lists (or optionals of them), as in cel-go; a catch-all
    // (dyn, dyn) overload let non-indexable operands pass the check and fail at evaluation.
    [Theory]
    [InlineData("m[?'k']")]
    [InlineData("m[?0]")]
    [InlineData("1[?'k']")]
    [InlineData("'abc'[?0]")]
    [InlineData("optional.of(1)[?'k']")]
    [InlineData("optional.of('abc')[?0]")]
    public void OptionalIndex_RejectsNonIndexableOperands(string expression)
    {
        AssertCheckError(expression, "found no matching overload for '_[?_]'", OptionalStructSettings());
    }

    [Fact]
    public void OptionalIndex_KeepsPreciseAndDynTypes()
    {
        var s = OptionalStructSettings();
        AssertType("d[?'k']", CelType.Optional(CelType.Dyn), s);
        AssertType("d[?0]", CelType.Optional(CelType.Dyn), s);
        AssertType("dyn(m)[?'k']", CelType.Optional(CelType.Dyn), s);
        AssertType("optional.of(d)[?'k']", CelType.Optional(CelType.Dyn), s);
        AssertType("{'a': 1}[?'a']", CelType.Optional(CelType.Int), s);
        AssertType("[1, 2][?0]", CelType.Optional(CelType.Int), s);
        AssertType("optional.of({'a': 1})[?'a']", CelType.Optional(CelType.Int), s);
        AssertType("optional.of([1, 2])[?0]", CelType.Optional(CelType.Int), s);
        AssertType("{'a': {'b': 1}}[?'a'][?'b']", CelType.Optional(CelType.Int), s);
        AssertType("[[1], [2]][?0][?0]", CelType.Optional(CelType.Int), s);
    }

    private sealed class MsgProvider : ITypeProvider
    {
        public CelType? FindStructType(string name) => name is "Msg" or "Inner" ? CelType.Struct(name) : null;

        public CelType? FindStructFieldType(string messageName, string fieldName) => (messageName, fieldName) switch
        {
            ("Msg", "s") => CelType.String,
            ("Msg", "ts") => CelType.Timestamp,
            ("Msg", "inner") => CelType.Struct("Inner"),
            ("Inner", "x") => CelType.String,
            _ => null,
        };

        public CelValue? FindIdent(string name) => null;

        public CelValue NewValue(string messageName, IReadOnlyList<KeyValuePair<string, CelValue>> fields) =>
            new ErrorValue("not supported");
    }
}
