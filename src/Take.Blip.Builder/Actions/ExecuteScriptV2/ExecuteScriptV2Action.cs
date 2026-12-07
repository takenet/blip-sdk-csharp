using System;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Lime.Protocol;
using Microsoft.ClearScript;
using Microsoft.ClearScript.V8;
using Newtonsoft.Json.Linq;
using Serilog;
using Blip.Ai.Bot.Monitoring.Logging.Interface;
using Blip.Ai.Bot.Monitoring.Logging.Services;
using Blip.Ai.Bot.Monitoring.Logging.Models;
using Take.Blip.Builder.Actions.ExecuteScriptV2.Functions;
using Take.Blip.Builder.Hosting;
using Take.Blip.Builder.Utils;

namespace Take.Blip.Builder.Actions.ExecuteScriptV2
{
    /// <inheritdoc />
    public class ExecuteScriptV2Action : ActionBase<ExecuteScriptV2Settings>
    {
        private readonly IConfiguration _configuration;
        private readonly IHttpClient _httpClient;
        private readonly ILogger _logger;
        private readonly IBlipLogger _blipMonitoringLogger;

        private const V8ScriptEngineFlags ENGINE_FLAGS =
            V8ScriptEngineFlags.AddPerformanceObject |
            V8ScriptEngineFlags.EnableTaskPromiseConversion |
            V8ScriptEngineFlags.UseSynchronizationContexts |
            V8ScriptEngineFlags.EnableStringifyEnhancements |
            V8ScriptEngineFlags.EnableDateTimeConversion |
            V8ScriptEngineFlags.EnableValueTaskPromiseConversion |
            V8ScriptEngineFlags.HideHostExceptions;

        private readonly V8RuntimePool _runtimePool;

        private static readonly string[] OUTPUT_PARAMETERS_NAME = new string[] { nameof(ExecuteScriptV2Settings.OutputVariable).ToCamelCase() };

        /// <inheritdoc />
        public ExecuteScriptV2Action(
            IConfiguration configuration,
            IHttpClient httpClient,
            ILogger logger,
            IBlipLogger? blipMonitoringLogger = null)
            : this(configuration, httpClient, logger, V8RuntimePool.Shared, blipMonitoringLogger)
        {
        }

        /// <summary>With its own pool of runtimes, for tests.</summary>
        internal ExecuteScriptV2Action(
            IConfiguration configuration,
            IHttpClient httpClient,
            ILogger logger,
            V8RuntimePool runtimePool,
            IBlipLogger? blipMonitoringLogger = null)
            : base(nameof(ExecuteScriptV2), OUTPUT_PARAMETERS_NAME)
        {
            _runtimePool = runtimePool;
            HostSettings.CustomAttributeLoader = new LowerCaseMembersLoader();

            _configuration = configuration;
            _httpClient = httpClient;
            _logger = logger;
            _blipMonitoringLogger = blipMonitoringLogger ?? new NullBlipLogger();
        }

        /// <inheritdoc />
        public override async Task ExecuteAsync(IContext context, ExecuteScriptV2Settings settings,
            CancellationToken cancellationToken)
        {
            var sw = Stopwatch.StartNew();
            V8RuntimePool.Lease lease = null;
            var healthy = false;
            try
            {
                var arguments = await GetScriptArgumentsAsync(context, settings, cancellationToken);

                // With runtime reuse, the engine (a new context) is created in a runtime of the bot and
                // user's, kept for a few scripts (V8RuntimePool); otherwise in a new runtime, as before.
                if (_configuration.ExecuteScriptV2RuntimeReuse)
                {
                    lease = _runtimePool.Rent(V8RuntimePool.KeyOf(context));
                }

                using var engine = lease != null
                    ? lease.Runtime.CreateScriptEngine(ENGINE_FLAGS)
                    : new V8ScriptEngine(ENGINE_FLAGS);

                engine.DocumentSettings.AccessFlags |= DocumentAccessFlags.AllowCategoryMismatch;
                engine.MaxRuntimeHeapSize =
                    new UIntPtr((ulong)_configuration.ExecuteScriptV2MaxRuntimeHeapSize);
                engine.MaxRuntimeStackUsage =
                    new UIntPtr((ulong)_configuration.ExecuteScriptV2MaxRuntimeStackUsage);
                engine.AllowReflection = false;

                engine.RuntimeHeapSizeViolationPolicy = V8RuntimeViolationPolicy.Exception;

                // Create new token cancellation token with _configuration.ExecuteScriptV2Timeout based on the current token
                using var timeoutToken =
                    new CancellationTokenSource(_configuration.ExecuteScriptV2Timeout);
                using var linkedToken =
                    CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,
                        timeoutToken.Token);

                var time = new Time(_logger, context, settings, linkedToken.Token);

                engine.RegisterFunctions(settings, _httpClient, context, time, _logger,
                    linkedToken.Token);

                var result = engine.ExecuteInvoke(settings.Source, settings.Function,
                    _configuration.ExecuteScriptV2Timeout, arguments);

                var outputValue = await SetScriptResultAsync(context, settings, result, time, cancellationToken);

                var sensitiveData = new JObject { ["outputValue"] = outputValue };
                if (settings.InputVariables != null && arguments != null)
                    sensitiveData["inputVariables"] = JArray.FromObject(arguments);

                this.LogExecution(_blipMonitoringLogger, context, new JObject
                {
                    ["function"] = settings.Function,
                    ["source"] = settings.Source,
                    ["outputVariable"] = settings.OutputVariable,
                    ["captureExceptions"] = settings.CaptureExceptions,
                    ["elapsedMilliseconds"] = sw.ElapsedMilliseconds,
                }, sensitiveData);
                healthy = true;
            }
            catch (Exception ex)
            {
                this.LogError(_blipMonitoringLogger, context, new JObject
                {
                    ["function"] = settings.Function,
                    ["source"] = settings.Source,
                    ["outputVariable"] = settings.OutputVariable,
                    ["captureExceptions"] = settings.CaptureExceptions,
                    ["elapsedMilliseconds"] = sw.ElapsedMilliseconds,
                }, ex);

                if (!settings.CaptureExceptions)
                {
                    throw;
                }

                string exceptionMessage = null;

                try
                {
                    exceptionMessage =
                        await _captureException(context, settings, cancellationToken, ex);
                }
                finally
                {
                    var trace = context.GetCurrentActionTrace();
                    if (trace != null)
                    {
                        trace.Warning = exceptionMessage ??
                                        "An error occurred while executing the script.";
                    }
                }
            }
            finally
            {
                // A runtime goes back only after a script that ended well; any failure drops it.
                _runtimePool.Return(lease, healthy,
                    (ulong)_configuration.ExecuteScriptV2MaxRuntimeHeapSize);
            }
        }

        private async Task<string> _captureException(IContext context,
            ExecuteScriptV2Settings settings,
            CancellationToken cancellationToken, Exception ex)
        {
            string exceptionMessage;

            if (ex is ScriptEngineException ||
                ex is ScriptInterruptedException ||
                ex is TimeoutException ||
                ex is ArgumentException ||
                ex is ValidationException ||
                ex is OperationCanceledException)
            {
                exceptionMessage = ex.Message;
            }
            else
            {
                var traceId = Activity.Current?.Id ?? Guid.NewGuid().ToString();

                exceptionMessage =
                    $"Internal script error, please contact the support with the following id: {traceId}";

                _logger.Error(ex, "Internal unknown bot error, support trace id: {TraceId}",
                    traceId);
            }

            if (!settings.ExceptionVariable.IsNullOrEmpty())
            {
                await context.SetVariableAsync(settings.ExceptionVariable,
                    exceptionMessage,
                    cancellationToken);
            }

            return exceptionMessage;
        }

        private static async Task<object[]> GetScriptArgumentsAsync(
            IContext context, ExecuteScriptV2Settings settings, CancellationToken cancellationToken)
        {
            if (settings.InputVariables == null || settings.InputVariables.Length <= 0)
            {
                return null;
            }

            object[] arguments = new object[settings.InputVariables.Length];
            for (int i = 0; i < arguments.Length; i++)
            {
                arguments[i] =
                    await context.GetVariableAsync(settings.InputVariables[i],
                        cancellationToken);
            }

            return arguments;
        }

        private static async Task<string> SetScriptResultAsync(
            IContext context, ExecuteScriptV2Settings settings, object result, Time time,
            CancellationToken cancellationToken)
        {
            var data = await ScriptObjectConverter.ToStringAsync(result, time, cancellationToken);

            if (data != null)
            {
                await context.SetVariableAsync(settings.OutputVariable, data, cancellationToken);
            }
            else
            {
                await context.DeleteVariableAsync(settings.OutputVariable, cancellationToken);
            }

            return data;
        }
    }
}