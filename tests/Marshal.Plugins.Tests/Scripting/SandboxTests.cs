using System.Diagnostics;
using Marshal.Abstractions;
using Marshal.Plugins.Scripting;

namespace Marshal.Plugins.Tests.Scripting;

[Collection(MeasuredTests.Name)]
public sealed class SandboxTests
{
    // Short limits keep the suite fast; the mechanism is the same.
    private static readonly PluginLimits _short = PluginLimits.Default with { TotalTime = TimeSpan.FromSeconds(2) };

    // 250 levels of syntax in every one of 200 nested calls.
    private const string Deep250 = "n > 0 ? [[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[f(n + 1)]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]] : 0";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Globals_AreExactlyTheAllowlist()
    {
        Result<string> names = await new ScriptRunner().RunAsync("return Object.getOwnPropertyNames(globalThis).sort();");

        Assert.Equal(
            ["Array", "Boolean", "Date", "Error", "Infinity", "JSON", "Map", "Math", "NaN", "Number", "Object", "RangeError", "RegExp", "Set", "String", "Symbol", "SyntaxError", "TypeError", "decodeURIComponent", "encodeURIComponent", "globalThis", "isFinite", "isNaN", "parseFloat", "parseInt", "undefined"],
            System.Text.Json.JsonSerializer.Deserialize<string[]>(names.Value)!);
    }

    [Fact]
    public async Task HostFunctions_ExposeNoDotNetMembers()
    {
        Result<string> result = await new ScriptRunner().RunAsync("""
            const seen = [];
            const visit = (value, path) => {
              if (path.length > 4 || value === null || (typeof value !== 'object' && typeof value !== 'function')) return;
              for (const key of Object.getOwnPropertyNames(value)) {
                seen.push(key);
                if (key !== 'caller' && key !== 'callee' && key !== 'arguments') visit(value[key], [...path, key]);
              }
            };
            visit(marshal, []);
            return seen.filter(key => /GetType|Invoke|Method|Target|Assembly|Dispose/.test(key));
            """);

        Assert.Equal("[]", result.Value);
    }

    [Theory]
    [InlineData("eval('1 + 1')")]
    [InlineData("(() => {}).constructor('return 7')()")]
    [InlineData("new (Object.getPrototypeOf(function () {}).constructor)('return 7')()")]
    public async Task CodeFromText_Fails(string expression)
    {
        Result<string> result = await new ScriptRunner().RunAsync($"return {expression};");

        Assert.Equal("plugin.failed", result.Error.Code);
    }

    [Theory]
    [InlineData("import fs from 'fs'; export function run() {}", 1)]
    [InlineData("export function run() {}\nexport * from './other.js';", 2)]
    [InlineData("export { run } from './other.js';", 1)]
    [InlineData("export function run() {\n  return import('fs'); }", 2)]
    [InlineData("export function run() { return import.meta; }", 1)]
    public void Import_RejectedAtLoad(string source, int line)
    {
        PluginScriptParse parsed = new ScriptRunner().Host.Parse(source, ["run"]);

        Assert.Null(parsed.Script);
        Assert.Contains(parsed.Problems, problem => problem.File == "plugin.js" && problem.Line == line && problem.Message.Contains("one file", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("export function run() {", "syntax")]
    [InlineData("function run() {}", "run")]
    [InlineData("export const run = 5;", "run")]
    [InlineData("export async function run() {}", "async")]
    [InlineData("export function run() { return (async () => 1)(); }", "async")]
    [InlineData("await 1; export function run() {}", "async")]
    [InlineData("export function* run() {}", "generator")]
    [InlineData("export function run() { return [...{ *[Symbol.iterator]() { yield 1; } }]; }", "generator")]
    [InlineData("export function run() { return 7n ** 30000000n; }", "BigInt")]
    public void InvalidScript_RejectedAtLoad(string source, string expected)
    {
        PluginScriptParse parsed = new ScriptRunner().Host.Parse(source, ["run"]);

        Assert.Null(parsed.Script);
        Assert.Contains(parsed.Problems, problem => problem.Message.Contains(expected, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("export const run = () => 1;")]
    [InlineData("export const run = function () { return 1; };")]
    [InlineData("function go() { return 1; }\nexport { go as run };")]
    [InlineData("const run = () => 1;\nexport { run };")]
    public async Task ExportForms_Accepted(string source)
    {
        Assert.Equal("1", (await new ScriptRunner().RunSourceAsync(source)).Value);
    }

    [Theory]
    [InlineData("[", "]", 100_000)]
    [InlineData("(", "1)", 100_000)]
    [InlineData("1+", "1", 100_000)]
    [InlineData("!", "1", 200_000)]
    [InlineData("a=>", "1", 60_000)]
    [InlineData("1+", "1", 1_000)]
    public void DeeplyNestedSource_RejectedWithoutEndingTheProcess(string open, string close, int count)
    {
        string source = $"export const run = () => {string.Concat(Enumerable.Repeat(open, count))}{(close.Length > 0 && open is "[" or "(" ? "1" + new string(close[^1], count) : close)};";

        Assert.NotEmpty(new ScriptRunner().Host.Parse(source, ["run"]).Problems);
    }

    [Fact]
    public async Task State_IsNotSharedBetweenCalls()
    {
        var runner = new ScriptRunner();
        PluginScript script = runner.Host.Parse("""
            let count = 0;
            export function run() {
              count++;
              globalThis.leak = (globalThis.leak ?? 0) + 1;
              Array.prototype.poison = (Array.prototype.poison ?? 0) + 1;
              return [count, globalThis.leak, Array.prototype.poison];
            }
            """, ["run"]).Script!;

        Assert.Equal("[1,1,1]", (await runner.RunAsync(script)).Value);
        Assert.Equal("[1,1,1]", (await runner.RunAsync(script)).Value);
    }

    [Theory]
    [InlineData("while (true) {}")]
    [InlineData("for (;;) { try { while (true) {} } catch (e) { continue; } finally { continue; } }")]
    [InlineData("const f = () => { try { f(); } catch (e) { f(); } finally { f(); } }; f(); return 1;")]
    [InlineData("return /^(a+)+$/.test('a'.repeat(40) + 'b');")]
    public async Task EndlessWork_EndsWithLimit(string body)
    {
        var watch = Stopwatch.StartNew();

        Result<string> result = await new ScriptRunner { Limits = _short }.RunAsync(body);

        Assert.Equal("plugin.limit", result.Error.Code);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
    }

    [Theory]
    [InlineData("const a = []; while (true) a.push('x'.repeat(1000) + a.length);")]
    [InlineData("return 'x'.repeat(2 ** 29).length;")]
    [InlineData("return 'x'.padStart(2 ** 29).length;")]
    [InlineData("return new Array(2 ** 32 - 1).join('x').length;")]
    [InlineData("return 'a'.repeat(20000).replaceAll('a', 'b'.repeat(20000)).length;")]
    [InlineData("return 'a'.repeat(20000).replace(/a/g, 'b'.repeat(20000)).length;")]
    [InlineData("return 'a'.repeat(100000).replace(/(?=(.*))a/g, '$1').length;")]
    [InlineData("return encodeURIComponent('\\u20ac'.repeat(10000000)).length;")]
    [InlineData("return '\\ufdfa'.repeat(10000000).normalize('NFKD').length;")]
    [InlineData("return new Uint8Array(1e9).length;")]
    [InlineData("return new ArrayBuffer(1e9).byteLength;")]
    public async Task HugeMemory_FailsWithoutUsingIt(string body)
    {
        long before = GC.GetTotalAllocatedBytes();

        Result<string> result = await new ScriptRunner().RunAsync(body);

        Assert.Contains(result.Error.Code, (string[])["plugin.limit", "plugin.failed"]);
        Assert.True(GC.GetTotalAllocatedBytes() - before < 400_000_000, $"allocated {(GC.GetTotalAllocatedBytes() - before) / 1_000_000} MB");
    }

    [Theory]
    [InlineData("return new Array(1000).fill(20000000).map('x'.repeat, 'x').length;")]
    [InlineData("return Array.from({ length: 1000 }, 'x'.repeat.bind('x', 20000000)).length;")]
    [InlineData("const s = 'x'.repeat(10000000); return new Array(1000).fill(1).map(String.prototype.toUpperCase, s).length;")]
    [InlineData("const a = new Array(100000).fill(0); return new Array(5000).fill(0).map(Array.prototype.slice, a).length;")]
    [InlineData("const a = new Array(100000).fill(0); return new Array(5000).fill(0).map(Array.prototype.map.bind(a, Math.abs)).length;")]
    [InlineData("const s = 'x'.repeat(10000000); return new Array(1000).fill(0).map(String.prototype.toUpperCase.call.bind(String.prototype.toUpperCase, s)).length;")]
    [InlineData("return 'x'.repeat(5000000).match(/x/g).length;")]
    [InlineData("return /(x)/g[Symbol.match]('x'.repeat(5000000)).length;")]
    [InlineData("return RegExp.escape('-'.repeat(14000000)).length;")]
    [InlineData("return Object.keys('x'.repeat(5000000)).length;")]
    [InlineData("return Object.entries(new String('x'.repeat(5000000))).length;")]
    [InlineData("return Object.assign({}, 'x'.repeat(5000000)).length;")]
    [InlineData("return Object.getOwnPropertyDescriptors('x'.repeat(5000000)).length;")]
    [InlineData("marshal.http.get('api', 'x', { query: 'x'.repeat(5000000) }); return 1;")]
    public async Task BuiltInsWithoutOwnStatements_CountAgainstTheMemory(string body)
    {
        long before = GC.GetTotalAllocatedBytes();

        Result<string> result = await new ScriptRunner().RunAsync(body);

        Assert.Equal("plugin.limit", result.Error.Code);
        Assert.True(GC.GetTotalAllocatedBytes() - before < 200_000_000, $"allocated {(GC.GetTotalAllocatedBytes() - before) / 1_000_000} MB");
    }

    [Fact]
    public async Task WrappedBuiltIns_BehaveLikeTheOriginals()
    {
        Result<string> result = await new ScriptRunner().RunAsync("""
            const sticky = /a/gy;
            return [
              'a1b22'.match(/\d+/g), 'abc'.match(/x/g), 'a1'.match(/(\d)/).index, 'abc'.match('b')[0], 'ab'.match(/(?:)/g), 'aab'.match(sticky), sticky.lastIndex,
              'ab'.padStart(4, '-'), 'Ab'.toUpperCase(), ' a '.trim(), [1, 2, 3].slice(1), [1, 2].map(n => n * 2), [3, 1, 2].toSorted(), [1].concat([2], 3),
              Array.from({ length: 2 }, (_, i) => i), Array.from('ab'), Math.max.apply(null, [1, 3]), [].slice.call([1, 2], 1),
              Object.keys({ a: 1 }), Object.entries({ a: 1 }), Object.assign({ a: 1 }, { b: 2 }), Object.keys('ab'),
              [''.repeat.name, ''.repeat.length, [].map.name, [].map.length, Object.assign.length], [1, 2, 3].map(function () { return this.k; }, { k: 1 }),
            ];
            """);

        Assert.Equal(
            """[["1","22"],null,1,"b",["","",""],["a","a"],0,"--ab","AB","a",[2,3],[2,4],[1,2,3],[1,2,3],[0,1],["a","b"],3,[2],["a"],[["a",1]],{"a":1,"b":2},["0","1"],["repeat",1,"map",1,2],[1,1,1]]""",
            result.Value);
    }

    [Fact]
    public async Task ThreadCannotStart_PlaceIsGivenBack()
    {
        var runner = new ScriptRunner { Limits = PluginLimits.Default with { ParallelCalls = 1, TotalTime = TimeSpan.FromSeconds(1) } };
        PluginScript script = runner.Host.Parse("export function run() { return 1; }", ["run"]).Script!;
        runner.Host.StartThread = _ => throw new InsufficientMemoryException();

        Assert.Equal("plugin.failed", (await runner.RunAsync(script)).Error.Code);
        runner.Host.StartThread = thread => thread.Start();

        Assert.Equal("1", (await runner.RunAsync(script)).Value);
    }

    [Theory]
    [InlineData("return JSON.stringify(nested);")]
    [InlineData("return String(nested);")]
    [InlineData("return nested + '';")]
    [InlineData("return nested.join();")]
    [InlineData("return nested.toLocaleString();")]
    [InlineData("return nested.flat(Infinity).length;")]
    [InlineData("return nested;")]
    [InlineData("return JSON.stringify([1], (k, v) => [v]);")]
    [InlineData("return JSON.parse('[1,2]', function (k) { if (k === '0') this[1] = nested; return 1; });")]
    [InlineData("marshal.http.request('api', { path: 'x', json: nested }); return 1;")]
    public async Task DeeplyNestedValue_FailsWithoutEndingTheProcess(string body)
    {
        var watch = Stopwatch.StartNew();

        Result<string> result = await new ScriptRunner { Limits = _short }.RunAsync($"let nested = []; for (let i = 0; i < 200000; i++) nested = [nested]; {body}");

        Assert.True(result.IsFailure);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
    }

    [Theory]
    [InlineData("let s = ''; for (let i = 0; i < 200000; i++) s = 'x' + s; return s.length + s.charCodeAt(5);")]
    [InlineData("let f = () => 1; for (let i = 0; i < 100000; i++) f = f.bind(null); return f();")]
    [InlineData("let o = {}; for (let i = 0; i < 100000; i++) o = Object.create(o); return typeof o.missing;")]
    [InlineData("const g = n => ({ [Symbol.iterator]: () => { let done = false; return { next: () => { if (done) return { done }; done = true; return { value: n > 0 ? [...g(n - 1)].length : 0, done: false }; } }; } }); return [...g(20000)].length;")]
    [InlineData("const g = n => [...{ [Symbol.iterator]: () => ({ next: () => ({ done: true, n: n > 0 ? g(n - 1) : 0 }) }) }]; return g(100000);")]
    [InlineData("const g = n => [1].map(() => n > 0 ? g(n - 1) : 0); return g(100000).length;")]
    [InlineData("const g = n => ({ toString: () => n > 0 ? `${g(n - 1)}` : '' }); return `${g(100000)}`;")]
    [InlineData("const g = n => 'a'.replace('a', () => n > 0 ? g(n - 1) : ''); return g(100000);")]
    [InlineData("const g = n => ({ get x() { return n > 0 ? g(n - 1).x : 0; } }); return g(100000).x;")]
    [InlineData("const g = n => new Map([[1, 1]]).forEach(() => n > 0 ? g(n - 1) : 0); g(100000);")]
    [InlineData("const g = n => [2, 1].sort(() => n > 0 ? g(n - 1).length : 0); return g(100000);")]
    [InlineData("class A { constructor(n) { this.x = n > 0 ? new A(n - 1) : 0; } } new A(100000);")]
    [InlineData("const g = n => new Set({ [Symbol.iterator]: () => ({ next: () => ({ done: n === 0 || g(n - 1) }) }) }); g(100000);")]
    [InlineData("return new RegExp('('.repeat(100000) + ')'.repeat(100000)).test('x');")]
    [InlineData("const f = n => " + Deep250 + "; return f(1);")]
    [InlineData("let s = 'x'; while (true) s += s;")]
    [InlineData("return ''.concat(...new Array(100000).fill('x'.repeat(1000000))).length;")]
    [InlineData("return new Array(100000).fill('x'.repeat(1000000)).join().length;")]
    [InlineData("return 'a'.repeat(100000).split(/(?=(.*))a/).length;")]
    public async Task NativeRecursionAndGrowth_NeverEndsTheProcess(string body)
    {
        long before = GC.GetTotalAllocatedBytes();
        var watch = Stopwatch.StartNew();

        await new ScriptRunner { Limits = _short }.RunAsync(body);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
        Assert.True(GC.GetTotalAllocatedBytes() - before < 400_000_000, $"allocated {(GC.GetTotalAllocatedBytes() - before) / 1_000_000} MB");
    }

    [Fact]
    public async Task NothingOutsideTheAllowlist_IsReachable()
    {
        Result<string> result = await new ScriptRunner().RunAsync("""
            const seen = new Set();
            const names = new Set();
            const pending = [globalThis, marshal, marshal.http.get('api', 'x'), () => {}, /x/, [].keys(), new Map().keys(), new Set().keys(), ''[Symbol.iterator](), 'a'.matchAll(/a/g), Symbol.prototype, new Error('x')];
            while (pending.length > 0) {
              const value = pending.pop();
              if (value === null || (typeof value !== 'object' && typeof value !== 'function') || seen.has(value)) continue;
              seen.add(value);
              if (typeof value === 'function') names.add(value.name);
              pending.push(Object.getPrototypeOf(value));
              for (const key of [...Object.getOwnPropertyNames(value), ...Object.getOwnPropertySymbols(value)]) {
                const property = Object.getOwnPropertyDescriptor(value, key);
                pending.push(property.value, property.get, property.set);
              }
            }
            return [...names].filter(name => /Array$|Buffer|Promise|Proxy|Reflect|Realm|Atomics|Temporal|Intl|Weak|Finalization|Disposable|BigInt|DataView|Async|Iterator$|eval/.test(name) && name !== 'Array' && name !== 'isArray').sort();
            """);

        Assert.Equal("[]", result.Value);
    }

    [Fact]
    public async Task ReplacedBuiltIns_BehaveLikeTheOriginals()
    {
        Result<string> result = await new ScriptRunner().RunAsync("""
            return [
              [1, [2, [3]], null, undefined].join('-'), String([1, [2, 3]]), `${[4]}`, [1, [2, [3, [4]]]].flat(), [1, [2, [3]]].flat(Infinity), [].join(),
              'a-b-c'.replace('-', '+'), 'a-b-c'.replaceAll('-', '$$'), 'John Doe'.replace(/(\w+) (\w+)/, '$2, $1'), 'abc'.replace('b', "[$`|$&|$']"),
              'abc'.replace(/(?<x>b)/, '<$<x>>'), 'aXbX'.replace(/x/gi, (m, i) => m + i), 'ab'.replace('b', '$3'),
              'a1b22c'.split(/\d+/), 'a1b2c'.split(/(\d)/), 'abc'.split(/(?:)/), 'a,b,c'.split(/,/, 2), ''.split(/x/), 'a,b'.split(','), 'ab'.split(/b/),
              encodeURIComponent('ä b&c'), decodeURIComponent('%C3%A4'), 'á'.normalize('NFC').length,
              JSON.stringify({ a: [1, 'x', null, undefined], b: undefined, c: new Date(0), d: () => 1 }), JSON.stringify('q"'),
            ];
            """);

        Assert.Equal(
            """["1-2,3--","1,2,3","4",[1,2,[3,[4]]],[1,2,3],"","a+b-c","a$b$c","Doe, John","a[a|b|c]c","a<b>c","aX1bX3","a$3",["a","b","c"],["a","1","b","2","c"],["a","b","c"],["a","b"],[""],["a","b"],["a",""],"%C3%A4%20b%26c","ä",1,"{\"a\":[1,\"x\",null,null],\"c\":\"1970-01-01T00:00:00.000Z\"}","\"q\\\"\""]""",
            System.Text.Json.Nodes.JsonNode.Parse(result.Value)!.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    [Fact]
    public async Task WaitingInHostCalls_EndsWithTheTotalTime()
    {
        var runner = new ScriptRunner { Limits = _short };
        runner.Http.Answer = async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new UnreachableException();
        };
        var watch = Stopwatch.StartNew();

        Result<string> result = await runner.RunAsync("for (;;) { try { marshal.http.get('api', 'x'); } catch (e) {} }");

        Assert.Equal("plugin.limit", result.Error.Code);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), $"took {watch.Elapsed}");
    }

    [Fact]
    public async Task CancelledTurn_EndsTheCall()
    {
        var runner = new ScriptRunner();
        using var turn = new CancellationTokenSource();
        var aborted = new TaskCompletionSource();
        runner.Http.Answer = async (_, cancellationToken) =>
        {
            await turn.CancelAsync();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            finally
            {
                aborted.SetResult();
            }

            throw new UnreachableException();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync("return marshal.http.get('api', 'x').status;", cancellationToken: turn.Token));
        await aborted.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
    }

    [Fact]
    public async Task ParallelCalls_AreBounded()
    {
        var runner = new ScriptRunner { Limits = PluginLimits.Default with { ParallelCalls = 2 } };
        int running = 0, most = 0;
        runner.Http.Answer = async (_, cancellationToken) =>
        {
            int now = Interlocked.Increment(ref running);
            InterlockedMax(ref most, now);
            await Task.Delay(50, cancellationToken);
            Interlocked.Decrement(ref running);
            return new Marshal.Plugins.Http.PluginHttpResponse(200, null, []);
        };

        Result<string>[] results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => runner.RunAsync("return marshal.http.get('api', 'x').status;")));

        Assert.All(results, result => Assert.Equal("200", result.Value));
        Assert.Equal(2, most);
    }

    [Fact]
    public async Task MarshalObject_HasExactlyTheDocumentedMembers()
    {
        var runner = new ScriptRunner { Settings = new() { ["maxWind"] = System.Text.Json.JsonSerializer.SerializeToElement(35) } };

        Result<string> result = await runner.RunAsync("return [Object.keys(marshal), Object.keys(marshal.http), marshal.settings, marshal.language, marshal.timeZone, args, Object.isFrozen(marshal), Object.isFrozen(marshal.http)];", new { name = "west" });

        Assert.Equal("""[["http","settings","language","timeZone","now","log","fail"],["get","request"],{"maxWind":35},"de","Europe/Vienna",{"name":"west"},true,true]""", result.Value);
    }

    [Fact]
    public async Task Http_RequestAndResponse()
    {
        var runner = new ScriptRunner();

        Result<string> result = await runner.RunAsync("""
            const a = marshal.http.get('api', 'x', { query: { q: 'a b', n: 2, skip: undefined }, accept: 'text/plain' });
            const b = marshal.http.request('api', { method: 'POST', path: 'y', json: { v: 1 } });
            const c = marshal.http.request('api', { method: 'PUT', path: 'z', form: { k: 'ä&b' } });
            const d = marshal.http.request('api', { method: 'PATCH', path: 'w', text: 'plain' });
            return [a.status, a.ok, a.contentType, a.text(), a.json().ok];
            """);

        Assert.Equal("""[200,true,"application/json","{\"ok\":true}",true]""", result.Value);
        Assert.Equal([("GET", "x", null, null), ("POST", "y", "{\"v\":1}", "application/json"), ("PUT", "z", "k=%C3%A4%26b", "application/x-www-form-urlencoded"), ("PATCH", "w", "plain", "text/plain")],
            runner.Http.Requests.Select(request => (request.Method, request.Path, request.Body, request.ContentType)));
        Assert.Equal([new("q", "a b"), new("n", "2")], runner.Http.Requests[0].Query);
        Assert.Equal("text/plain", runner.Http.Requests[0].Accept);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }
}
