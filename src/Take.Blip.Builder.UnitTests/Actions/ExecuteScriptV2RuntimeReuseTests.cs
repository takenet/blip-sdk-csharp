using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lime.Protocol;
using Microsoft.ClearScript.V8;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Serilog;
using Take.Blip.Builder.Actions.ExecuteScriptV2;
using Take.Blip.Builder.Hosting;
using Take.Blip.Builder.Utils;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions
{
    /// <summary>
    /// ExecuteScriptV2 with <see cref="IConfiguration.ExecuteScriptV2RuntimeReuse"/> on: a script must
    /// leave the context as it does with the option off, run after run in reused runtimes, and see
    /// nothing a script before it wrote.
    /// </summary>
    public class ExecuteScriptV2RuntimeReuseTests
    {
        private const string Fill =
            "function fill(t, v) { var s = String(t === undefined || t === null ? '' : t); for (var k in v) { if (v.hasOwnProperty(k)) { s = s.split('{' + k + '}').join(String(v[k])); } } return s; } function run(t, p) { return fill(t, { portal: p, empresa: 'Blip' }); }";

        private const string Coalesce =
            "function run(a, b) { var s = String(a === undefined || a === null ? '' : a).trim(); return s ? s : String(b === undefined || b === null ? '' : b); }";

        public static IEnumerable<object[]> Scripts()
        {
            yield return Case("fill", Fill, new[] { "text", "portal" }, false);
            yield return Case("coalesce empty", Coalesce, new[] { "blank", "fallback" }, false);
            yield return Case("coalesce value", Coalesce, new[] { "text", "fallback" }, false);
            yield return Case("object and array", "function run(a) { var o = JSON.parse(a); return o.items.map(function (i) { return { n: i.n, v: (i.v * 1.01).toFixed(2) }; }); }", new[] { "offer" }, false);
            yield return Case("undefined deletes", "function run() { return undefined; }", null, false);
            yield return Case("null deletes", "function run() { return null; }", null, false);
            yield return Case("number", "function run() { return 1.5 * 3; }", null, false);
            yield return Case("boolean", "function run() { return true; }", null, false);
            yield return Case("accents and quotes", "function run() { return 'Zé \"já\" \\n ç'; }", null, false);
            yield return Case("captured error", "function run() { throw new Error('failed here'); }", null, true);
            yield return Case("captured syntax error", "function run( { return 1; }", null, true);
            yield return Case("captured missing variable", "function run() { return doesNotExist.x; }", null, true);
            yield return Case("context", "async function run() { var v = await context.getVariableAsync('text'); await context.setVariableAsync('written', v + '!'); return v.length; }", null, false);
            yield return Case("promise", "async function run() { return await Promise.resolve('ok'); }", null, false);
        }

        private static object[] Case(string name, string source, string[] inputs, bool capture) =>
            new object[] { name, source, inputs, capture };

        [Theory]
        [MemberData(nameof(Scripts))]
        public async Task TheContextIsLeftAsWithoutReuse(string name, string source, string[] inputs, bool capture)
        {
            var settings = Settings(source, inputs, capture);
            using var pool = new V8RuntimePool(TimeSpan.FromHours(1));

            var expected = await RunAsync(Action(reuse: false, pool), settings);
            for (var run = 0; run < V8RuntimePool.UsesPerRuntime + 3; run++)
            {
                var actual = await RunAsync(Action(reuse: true, pool), settings);
                Assert.True(expected.SequenceEqual(actual),
                    $"{name}, run {run}:\nwithout reuse:\n{string.Join("\n", expected)}\nwith reuse:\n{string.Join("\n", actual)}");
            }
        }

        /// <summary>One script writes, the next - in the same runtime - reads: nothing passes.</summary>
        [Theory]
        [InlineData("global", "function run() { globalThis.cpf = '12345678909'; return 'ok'; }", "function run() { return String(globalThis.cpf); }", "undefined")]
        [InlineData("global var", "var customer = 'Maria'; function run() { customer = 'Maria Souza'; return 'ok'; }", "function run() { return typeof customer; }", "undefined")]
        [InlineData("global function", "function secret() { return '12345678909'; } function run() { return 'ok'; }", "function run() { return typeof secret; }", "undefined")]
        [InlineData("Object prototype", "function run() { Object.prototype.cpf = '12345678909'; return 'ok'; }", "function run() { return String(({}).cpf); }", "undefined")]
        [InlineData("Array prototype", "function run() { Array.prototype.leaked = function () { return 'yes'; }; return 'ok'; }", "function run() { return typeof [].leaked; }", "undefined")]
        [InlineData("String prototype", "function run() { String.prototype.cpf = '12345678909'; return 'ok'; }", "function run() { return String(''.cpf); }", "undefined")]
        [InlineData("replaced JSON", "function run() { JSON.stringify = function () { return 'tampered'; }; return 'ok'; }", "function run() { return JSON.stringify({ a: 1 }); }", "{\"a\":1}")]
        [InlineData("property on Math", "function run() { Math.cpf = '12345678909'; return 'ok'; }", "function run() { return String(Math.cpf); }", "undefined")]
        [InlineData("Error prototype", "function run() { Error.prototype.toString = function () { return 'leaked'; }; return 'ok'; }", "function run() { return String(new Error('x')); }", "Error: x")]
        // The symbol registry is shared by the realms of an isolate (ECMA-262); what is hung on a
        // registered symbol is not: properties live in each realm's own objects.
        [InlineData("object on Symbol.for", "function run() { globalThis[Symbol.for('cpf')] = '12345678909'; Object.prototype[Symbol.for('cpf')] = '12345678909'; return 'ok'; }", "function run() { return String(globalThis[Symbol.for('cpf')]) + '/' + String(({})[Symbol.for('cpf')]); }", "undefined/undefined")]
        public async Task NothingAScriptLeavesReachesTheNext(string name, string first, string second, string expected)
        {
            using var pool = new V8RuntimePool(TimeSpan.FromHours(1));
            var action = Action(reuse: true, pool);

            await RunAsync(action, Settings(first, null, false));
            var after = await RunAsync(action, Settings(second, null, false));

            Assert.True(after.Contains("out=" + expected), $"{name}: {string.Join(" | ", after)}");
            Assert.Equal(1, pool.Created);
        }

        /// <summary>The control: in one context the same writes do pass, so the test above would see a leak.</summary>
        [Fact]
        public void InTheSameContextTheSameWritesDoLeak()
        {
            using var runtime = new V8Runtime();
            using var engine = runtime.CreateScriptEngine();
            engine.Execute("globalThis.cpf = '12345678909'; Object.prototype.leaked = 'yes';");

            Assert.Equal("12345678909", engine.Evaluate("String(globalThis.cpf)"));
            Assert.Equal("yes", engine.Evaluate("String(({}).leaked)"));
        }

        [Fact]
        public async Task ARuntimeServesOneUserOfOneBotAndIsReplacedAfterItsUses()
        {
            using var pool = new V8RuntimePool(TimeSpan.FromHours(1));
            var action = Action(reuse: true, pool);
            var settings = Settings(Coalesce, new[] { "text", "fallback" }, false);

            for (var run = 0; run < V8RuntimePool.UsesPerRuntime * 3; run++)
            {
                await RunAsync(action, settings, user: "a@0mn.io");
            }
            Assert.Equal(3, pool.Created);

            await RunAsync(action, settings, user: "b@0mn.io");
            Assert.Equal(4, pool.Created);
            await RunAsync(action, settings, user: "a@0mn.io", owner: "other@msging.net");
            Assert.Equal(5, pool.Created);
        }

        [Fact]
        public async Task AFailedScriptDropsItsRuntime()
        {
            using var pool = new V8RuntimePool(TimeSpan.FromHours(1));
            var action = Action(reuse: true, pool);

            await RunAsync(action, Settings(Coalesce, new[] { "text", "fallback" }, false));
            await RunAsync(action, Settings("function run() { throw new Error('x'); }", null, true));
            await RunAsync(action, Settings(Coalesce, new[] { "text", "fallback" }, false));

            Assert.Equal(2, pool.Created);
        }

        [Fact]
        public async Task ATimeoutAndTheHeapLimitBehaveAsWithoutReuse()
        {
            using var pool = new V8RuntimePool(TimeSpan.FromHours(1));
            var loop = Settings("function run() { while (true) {} }", null, true);
            var heap = Settings("function run() { var a = []; for (var i = 0; i < 1e7; i++) a.push({ i: i, s: 'xxxxxxxxxx' + i }); return a.length; }", null, true);

            foreach (var settings in new[] { loop, heap })
            {
                var expected = await RunAsync(Action(reuse: false, pool, small: true), settings);
                var actual = await RunAsync(Action(reuse: true, pool, small: true), settings);
                Assert.Equal(expected, actual);
                Assert.Contains("out=Visit {portal}. Thanks, {empresa}.",
                    await RunAsync(Action(reuse: true, pool, small: true), Settings(Coalesce, new[] { "text", "fallback" }, false)));
            }
        }

        [Fact]
        public async Task TheIdleCountStaysRightWhenScriptsEndAndStartTogether()
        {
            using var pool = new V8RuntimePool(TimeSpan.FromHours(1));

            await Task.WhenAll(Enumerable.Range(0, 16).Select(worker => Task.Run(() =>
            {
                for (var run = 0; run < 60; run++)
                {
                    var lease = pool.Rent($"key-{(worker + run) % 12}");
                    pool.Return(lease, healthy: run % 13 != 0, heapLimit: 0);
                    Assert.InRange(pool.IdleCount, 0, V8RuntimePool.IdleInAll);
                }
            })));

            var idle = pool.IdleCount;
            var created = pool.Created;
            for (var key = 0; key < 12; key++)
            {
                pool.Rent($"key-{key}");
            }
            Assert.Equal(0, pool.IdleCount);
            Assert.Equal(created + 12 - idle, pool.Created);
        }

        [Fact]
        public void AnIdleRuntimeIsLetGoWithoutAnotherScriptOfItsKey()
        {
            using var pool = new V8RuntimePool(TimeSpan.FromHours(1));
            pool.Return(pool.Rent("quiet"), healthy: true, heapLimit: 0);
            Assert.Equal(1, pool.IdleCount);

            pool.Sweep(DateTime.UtcNow.AddSeconds(1));

            Assert.Equal(0, pool.IdleCount);
        }

        private sealed class Limits : ConventionsConfiguration, IConfiguration
        {
            public bool Reuse { get; set; }
            public bool Small { get; set; }

            public override bool ExecuteScriptV2RuntimeReuse => Reuse;

            TimeSpan IConfiguration.ExecuteScriptV2Timeout =>
                Small ? TimeSpan.FromMilliseconds(300) : TimeSpan.FromSeconds(5);

            long IConfiguration.ExecuteScriptV2MaxRuntimeHeapSize => Small ? 2_000_000 : 10_000_000;
        }

        private static ExecuteScriptV2Action Action(bool reuse, V8RuntimePool pool, bool small = false)
        {
            var action = new ExecuteScriptV2Action(
                new Limits { Reuse = reuse, Small = small },
                Substitute.For<IHttpClient>(),
                Substitute.For<ILogger>(),
                pool);
            return action;
        }

        private static JObject Settings(string source, string[] inputs, bool capture)
        {
            var settings = new JObject
            {
                ["function"] = "run",
                ["source"] = source,
                ["outputVariable"] = "out",
                ["captureExceptions"] = capture,
                ["exceptionVariable"] = "error",
            };
            if (inputs != null)
            {
                settings["inputVariables"] = new JArray(inputs);
            }
            return settings;
        }

        /// <summary>What a run leaves: every variable written, what was deleted, and what was thrown.</summary>
        private static async Task<List<string>> RunAsync(
            ExecuteScriptV2Action action,
            JObject settings,
            string user = "a@0mn.io",
            string owner = "bot@msging.net")
        {
            var variables = new Dictionary<string, string>
            {
                ["text"] = "Visit {portal}. Thanks, {empresa}.",
                ["blank"] = "   ",
                ["fallback"] = "default value",
                ["portal"] = "https://example.com",
                ["offer"] = "{\"items\":[{\"n\":1,\"v\":123.45},{\"n\":2,\"v\":246.9}]}",
            };
            var deleted = new List<string>();
            var context = Substitute.For<IContext>();
            context.OwnerIdentity.Returns(Identity.Parse(owner));
            context.UserIdentity.Returns(Identity.Parse(user));
            context.GetVariableAsync(Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<string>())
                .Returns(call => variables.TryGetValue(call.ArgAt<string>(0), out var value) ? value : null);
            context.GetContextVariableAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(call => variables.TryGetValue(call.ArgAt<string>(0), out var value) ? value : null);
            context.SetVariableAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan>())
                .Returns(call =>
                {
                    variables[call.ArgAt<string>(0)] = call.ArgAt<string>(1);
                    return Task.CompletedTask;
                });
            context.DeleteVariableAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    deleted.Add(call.ArgAt<string>(0));
                    variables.Remove(call.ArgAt<string>(0));
                    return Task.CompletedTask;
                });

            var result = new List<string>();
            try
            {
                await action.ExecuteAsync(context, (JObject)settings.DeepClone(), CancellationToken.None);
            }
            catch (Exception ex)
            {
                result.Add($"throw {ex.GetType().Name}: {ex.Message}");
            }
            result.AddRange(variables.OrderBy(v => v.Key).Select(v => $"{v.Key}={v.Value}"));
            result.AddRange(deleted.Select(name => $"deleted {name}"));
            return result;
        }
    }
}
