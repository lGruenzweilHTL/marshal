using System.Diagnostics;
using Marshal.Abstractions;
using Marshal.Plugins.Scripting;

namespace Marshal.Plugins.Tests.Scripting;

[Collection(MeasuredTests.Name)]
public sealed class ScriptResultTests
{
    [Theory]
    [InlineData("return 'Zwei Türen offen';", "Zwei Türen offen")]
    [InlineData("return '';", "")]
    [InlineData("return { name: 'west', open: true, position: 4.5, none: null, skipped: undefined, fn() {} };", """{"name":"west","open":true,"position":4.5,"none":null}""")]
    [InlineData("return [1, undefined, () => 1, NaN, -0, 1e21];", "[1,null,null,null,0,1e+21]")]
    [InlineData("return null;", "null")]
    [InlineData("return 42;", "42")]
    [InlineData("return new Date(Date.UTC(2026, 0, 2, 3, 4, 5));", "\"2026-01-02T03:04:05.000Z\"")]
    [InlineData("return { at: new Date(0) };", "{\"at\":\"1970-01-01T00:00:00.000Z\"}")]
    [InlineData("return { toJSON() { return { a: 1 }; } };", "{\"a\":1}")]
    [InlineData("return { 'ä\"\\n': '\\u2028\\ud800' };", "{\"ä\\\"\\n\":\"\u2028\\ud800\"}")]
    [InlineData("return [new String('a'), new Number(1), new Boolean(false), Object.create({ inherited: 1 }), new Map([[1, 2]])];", "[\"a\",1,false,{},{}]")]
    [InlineData("marshal.log('x');", "done")]
    public async Task Value_BecomesTextOrJson(string body, string expected)
    {
        Result<string> result = await new ScriptRunner().RunAsync(body);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.ToString() : "");
        Assert.Equal(expected, result.Value);
    }

    [Fact]
    public async Task NestedBomb_EndsQuicklyWithTooLarge()
    {
        long before = GC.GetTotalAllocatedBytes();
        var watch = Stopwatch.StartNew();

        Result<string> result = await new ScriptRunner().RunAsync("let a = ['x']; for (let i = 0; i < 60; i++) a = [a, a]; return a;");

        Assert.Equal("plugin.output_too_large", result.Error.Code);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        Assert.True(GC.GetTotalAllocatedBytes() - before < 200_000_000);
    }

    [Theory]
    [InlineData("return 'x'.repeat(300000);")]
    [InlineData("return '\\u20ac'.repeat(100000);")]
    [InlineData("return ['x'.repeat(300000)];")]
    [InlineData("return { ['x'.repeat(300000)]: 1 };")]
    [InlineData("return ['\\u0001'.repeat(60000)];")]
    public async Task TooLongResult_FailsAndIsNotCut(string body)
    {
        Assert.Equal("plugin.output_too_large", (await new ScriptRunner().RunAsync(body)).Error.Code);
    }

    [Theory]
    [InlineData("const a = []; a.push(a); return a;")]
    [InlineData("const a = {}; a.self = { a }; return a;")]
    public async Task Cycle_Fails(string body)
    {
        Assert.True((await new ScriptRunner().RunAsync(body)).IsFailure);
    }

    [Fact]
    public async Task SlowGetter_CountsAgainstTheCall()
    {
        var runner = new ScriptRunner { Limits = PluginLimits.Default with { TotalTime = TimeSpan.FromSeconds(1) } };

        Assert.Equal("plugin.limit", (await runner.RunAsync("return { get a() { while (true) {} } };")).Error.Code);
    }

    [Fact]
    public async Task ReplacedPrototypes_DoNotRaiseTheLimit()
    {
        Result<string> result = await new ScriptRunner().RunAsync("""
            Array.prototype.toJSON = function () { return 'x'.repeat(400000); };
            Object.keys = () => ['x'.repeat(400000)];
            String.prototype.toJSON = () => 'y';
            return [1];
            """);

        Assert.Equal("plugin.output_too_large", result.Error.Code);
    }

    [Fact]
    public async Task Dates_UseTheUsersTimeZone()
    {
        Result<string> result = await new ScriptRunner().RunAsync("return [new Date(2026, 6, 1, 12).toISOString(), /^\\d{4}-\\d\\d-\\d\\dT\\d\\d:\\d\\d:\\d\\d[+-]\\d\\d:\\d\\d$/.test(marshal.now())];");

        Assert.Equal("[\"2026-07-01T10:00:00.000Z\",true]", result.Value);
    }
}
