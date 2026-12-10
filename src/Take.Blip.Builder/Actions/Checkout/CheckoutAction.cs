using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Blip.Ai.Bot.Monitoring.Logging.Interface;
using Blip.Ai.Bot.Monitoring.Logging.Services;
using Lime.Protocol;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Take.Blip.Builder.Actions.Checkout.Settings;
using Take.Blip.Builder.Hosting;
using Take.Blip.Client;
using Take.Blip.Client.Extensions.Builder.Checkout;
using Takenet.Iris.Messaging.Payment;

namespace Take.Blip.Builder.Actions.Checkout
{
    /// <summary>
    /// Represents the Payments action for the Checkout provider. It validates the block, asks the payment application
    /// to create a checkout through the Iris server, sends the order to the contact and writes the result to the
    /// output variable. It never lets an exception escape: any failure becomes an error output.
    /// </summary>
    public class CheckoutAction : ActionBase<CheckoutSettings>
    {
        private const string ACTION_TYPE = "Payments";
        private const int MAX_BODY_LENGTH = 1024;
        private static readonly string[] OUTPUT_PARAMETERS_NAME = new string[] { nameof(CheckoutSettings.OutputVariable).ToCamelCase() };

        private readonly ICheckoutExtension _checkoutExtension;
        private readonly ISender _sender;
        private readonly IConfiguration _configuration;
        private readonly IBlipLogger _blipMonitoringLogger;
        private readonly TimeSpan _commandTimeout;

        /// <summary>
        /// Initializes a new instance of the <see cref="CheckoutAction"/> class.
        /// </summary>
        /// <param name="checkoutExtension">The extension that sends the payment commands.</param>
        /// <param name="sender">The sender used to deliver the order to the contact.</param>
        /// <param name="configuration">The builder configuration, source of the command metadata.</param>
        /// <param name="blipMonitoringLogger">The monitoring logger.</param>
        public CheckoutAction(
            ICheckoutExtension checkoutExtension,
            ISender sender,
            IConfiguration configuration,
            IBlipLogger? blipMonitoringLogger = null)
            : this(checkoutExtension, sender, configuration, blipMonitoringLogger, CheckoutConstants.DefaultCommandTimeout)
        {
        }

        internal CheckoutAction(
            ICheckoutExtension checkoutExtension,
            ISender sender,
            IConfiguration configuration,
            IBlipLogger blipMonitoringLogger,
            TimeSpan commandTimeout)
            : base(ACTION_TYPE, OUTPUT_PARAMETERS_NAME)
        {
            _checkoutExtension = checkoutExtension;
            _sender = sender;
            _configuration = configuration;
            _blipMonitoringLogger = blipMonitoringLogger ?? new NullBlipLogger();
            _commandTimeout = commandTimeout;
        }

        internal TimeSpan CommandTimeout => _commandTimeout;

        /// <inheritdoc />
        public override async Task ExecuteAsync(IContext context, CheckoutSettings settings, CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            var outputVariable = ResolveOutputVariable(settings);

            try
            {
                if (settings.ProcessSavedCardResponse)
                {
                    await ProcessExitAsync(context, outputVariable, cancellationToken);
                    return;
                }

                await ProcessEntryAsync(context, settings, outputVariable, stopwatch, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                await WriteErrorAsync(context, outputVariable, CheckoutConstants.ERROR_DEPENDENCY_UNAVAILABLE, cancellationToken);
                LogCommandOutcome(context, stopwatch, CheckoutConstants.ERROR_DEPENDENCY_UNAVAILABLE);
            }
        }

        private async Task ProcessEntryAsync(IContext context, CheckoutSettings settings, string outputVariable, Stopwatch stopwatch, CancellationToken cancellationToken)
        {
            if (!TryValidateSettings(settings, out var methods, out var items))
            {
                await WriteErrorAsync(context, outputVariable, CheckoutConstants.ERROR_INVALID_SETTINGS, cancellationToken);
                return;
            }

            var channel = PaymentChannelResolver.Resolve(context);
            var isWhatsApp = string.Equals(channel, PaymentCheckoutRequest.CHANNEL_WHATSAPP, StringComparison.Ordinal);
            var requestMethods = MapMethods(methods);

            if (!isWhatsApp && (ContainsPix(requestMethods) || requestMethods.Count > 1))
            {
                await WriteErrorAsync(context, outputVariable, CheckoutConstants.ERROR_CHANNEL_NOT_SUPPORTED, cancellationToken);
                return;
            }

            var paymentKey = await GetOrCreatePaymentKeyAsync(context, cancellationToken);
            var request = BuildRequest(settings, methods, requestMethods, items, channel, paymentKey, context);
            var response = await SendCommandAsync(request, cancellationToken);

            if (!TryReadResult(response, requestMethods, out var result, out var errorCode))
            {
                await WriteErrorAsync(context, outputVariable, errorCode, cancellationToken);
                LogCommandOutcome(context, stopwatch, errorCode);
                return;
            }

            await SendOrderAsync(context, settings, requestMethods, result, items, isWhatsApp, cancellationToken);
            await WriteSentAsync(context, settings, outputVariable, paymentKey, result, cancellationToken);
            LogCommandOutcome(context, stopwatch, CheckoutConstants.STATUS_SENT);
        }

        private async Task ProcessExitAsync(IContext context, string outputVariable, CancellationToken cancellationToken)
        {
            var output = BuildOutput(CheckoutConstants.STATUS_FREE_TEXT, false, null, null, null);
            await context.SetVariableAsync(outputVariable, output, cancellationToken);
            await context.DeleteVariableAsync(CheckoutConstants.PAYMENT_PENDING_VARIABLE, cancellationToken);
            await context.DeleteVariableAsync(CheckoutConstants.PAYMENT_KEY_VARIABLE, cancellationToken);
            await context.DeleteVariableAsync(CheckoutConstants.PAYMENT_NOTICE_VARIABLE, cancellationToken);
        }

        private async Task SendOrderAsync(IContext context, CheckoutSettings settings, IReadOnlyList<string> requestMethods, PaymentCheckoutResult result, IReadOnlyList<PaymentProductItem> items, bool isWhatsApp, CancellationToken cancellationToken)
        {
            Document content;
            if (isWhatsApp)
            {
                content = PaymentOrderDetailsFactory.Create(settings, ResolveOrderType(settings), requestMethods, result, items);
            }
            else
            {
                content = new Lime.Messaging.Contents.WebLink
                {
                    Text = TextLimiter.Truncate(settings.Message, MAX_BODY_LENGTH),
                    Uri = new Uri(result.PaymentLink)
                };
            }

            await SendContentAsync(context, content, cancellationToken);
        }

        private async Task SendContentAsync(IContext context, Document content, CancellationToken cancellationToken)
        {
            var from = context.Input.Message.From;
            var message = new Message
            {
                Id = EnvelopeId.NewId(),
                To = from,
                Content = content
            };

            if (string.Equals(from?.Domain, CheckoutConstants.TUNNEL_DOMAIN, StringComparison.OrdinalIgnoreCase)
                && context.Input.Message.Metadata != null)
            {
                var metadata = context.Input.Message.Metadata;
                var copy = new Dictionary<string, string>(StringComparer.Ordinal);
                if (metadata.TryGetValue(CheckoutConstants.TUNNEL_OWNER_METADATA, out var owner))
                {
                    copy[CheckoutConstants.TUNNEL_OWNER_METADATA] = owner;
                }

                if (metadata.TryGetValue(CheckoutConstants.TUNNEL_ORIGINATOR_METADATA, out var originator))
                {
                    copy[CheckoutConstants.TUNNEL_ORIGINATOR_METADATA] = originator;
                }

                if (copy.Count > 0)
                {
                    message.Metadata = copy;
                }
            }

            await _sender.SendMessageAsync(message, cancellationToken);
        }

        private async Task<string> GetOrCreatePaymentKeyAsync(IContext context, CancellationToken cancellationToken)
        {
            var key = await context.GetVariableAsync(CheckoutConstants.PAYMENT_KEY_VARIABLE, cancellationToken);
            if (!string.IsNullOrWhiteSpace(key))
            {
                return key;
            }

            key = Guid.NewGuid().ToString("N");
            // The expiration keeps an interrupted execution from blocking the next entry forever.
            await context.SetVariableAsync(CheckoutConstants.PAYMENT_KEY_VARIABLE, key, cancellationToken, CheckoutConstants.PaymentKeyExpiration);
            return key;
        }

        private async Task<Command> SendCommandAsync(PaymentCheckoutRequest request, CancellationToken cancellationToken)
        {
            using (var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeoutSource.CancelAfter(_commandTimeout);
                return await _checkoutExtension.CreatePaymentCheckoutAsync(request, _configuration.ProcessCommandMetadatasToInsert, timeoutSource.Token);
            }
        }

        private async Task WriteSentAsync(IContext context, CheckoutSettings settings, string outputVariable, string paymentKey, PaymentCheckoutResult result, CancellationToken cancellationToken)
        {
            var inBlock = string.Equals(ResolveNotificationScope(settings), CheckoutSettings.NOTIFICATION_SCOPE_IN_BLOCK, StringComparison.Ordinal);
            var output = BuildOutput(CheckoutConstants.STATUS_SENT, inBlock, result.CheckoutId, result.ReferenceId, null);
            await context.SetVariableAsync(outputVariable, output, cancellationToken);

            if (inBlock)
            {
                await context.SetVariableAsync(CheckoutConstants.PAYMENT_KEY_VARIABLE, paymentKey, cancellationToken, CheckoutConstants.NoticeExpiration);
                var notice = new JObject { ["purchaseId"] = result.CheckoutId }.ToString(Formatting.None);
                await context.SetVariableAsync(CheckoutConstants.PAYMENT_NOTICE_VARIABLE, notice, cancellationToken, CheckoutConstants.NoticeExpiration);
            }
            else
            {
                await context.DeleteVariableAsync(CheckoutConstants.PAYMENT_KEY_VARIABLE, cancellationToken);
            }
        }

        private async Task WriteErrorAsync(IContext context, string outputVariable, string errorCode, CancellationToken cancellationToken)
        {
            var output = BuildOutput(CheckoutConstants.STATUS_ERROR, false, null, null, errorCode);
            await context.SetVariableAsync(outputVariable, output, cancellationToken);
            await context.DeleteVariableAsync(CheckoutConstants.PAYMENT_KEY_VARIABLE, cancellationToken);
            await context.DeleteVariableAsync(CheckoutConstants.PAYMENT_PENDING_VARIABLE, cancellationToken);
            await context.DeleteVariableAsync(CheckoutConstants.PAYMENT_NOTICE_VARIABLE, cancellationToken);
        }

        private void LogCommandOutcome(IContext context, Stopwatch stopwatch, string outcome)
        {
            var logData = new JObject
            {
                ["uri"] = CheckoutConstants.PAYMENT_LINK_URI,
                ["method"] = CommandMethod.Set.ToString(),
                ["status"] = outcome,
                ["elapsedMilliseconds"] = stopwatch.ElapsedMilliseconds
            };

            this.LogExecution(_blipMonitoringLogger, context, logData);
        }

        private static string ResolveOutputVariable(CheckoutSettings settings)
            => string.IsNullOrWhiteSpace(settings.OutputVariable) ? CheckoutConstants.DEFAULT_OUTPUT_VARIABLE : settings.OutputVariable.Trim();

        private static string BuildOutput(string status, bool awaitInput, string checkoutId, string referenceId, string errorCode)
        {
            var output = new JObject
            {
                ["status"] = status,
                ["awaitInput"] = awaitInput,
                ["checkoutId"] = checkoutId,
                ["referenceId"] = referenceId,
                ["errorCode"] = errorCode
            };

            return output.ToString(Formatting.None);
        }

        private static bool TryValidateSettings(CheckoutSettings settings, out PaymentMethodSettings[] methods, out List<PaymentProductItem> items)
        {
            methods = null;
            items = null;

            if (!string.Equals(settings.Provider, CheckoutSettings.PROVIDER_CHECKOUT, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(settings.Merchant)
                || !string.Equals(settings.Currency, CheckoutSettings.CURRENCY_BRL, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(settings.Message)
                || !IsTypeValid(settings.Type)
                || !IsNotificationScopeValid(settings.NotificationScope))
            {
                return false;
            }

            return TryValidateMethods(settings.Provider, settings.PaymentMethods, out methods)
                   && PaymentProductsReader.TryRead(settings.Products, out items);
        }

        private static bool TryValidateMethods(string blockProvider, PaymentMethodSettings[] methods, out PaymentMethodSettings[] validated)
        {
            validated = null;
            if (methods == null || methods.Length < 1 || methods.Length > 2)
            {
                return false;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < methods.Length; i++)
            {
                var method = methods[i];
                if (method == null
                    || (method.Provider != null && !string.Equals(method.Provider, blockProvider, StringComparison.Ordinal))
                    || !IsSupportedMethod(method.PaymentMethod)
                    || !seen.Add(method.PaymentMethod)
                    || !IsStatusMessagesValid(method.PaymentMethod, method.StatusMessages))
                {
                    return false;
                }
            }

            validated = methods;
            return true;
        }

        private static bool IsSupportedMethod(string method)
            => string.Equals(method, CheckoutSettings.PAYMENT_METHOD_LINK, StringComparison.Ordinal)
               || string.Equals(method, CheckoutSettings.PAYMENT_METHOD_PIX, StringComparison.Ordinal);

        private static bool IsStatusMessagesValid(string method, PaymentStatusMessagesSettings messages)
        {
            if (messages == null || string.IsNullOrWhiteSpace(messages.Mode))
            {
                return false;
            }

            if (string.Equals(messages.Mode, PaymentStatusMessages.MODE_DEFAULT, StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(messages.Mode, PaymentStatusMessages.MODE_CUSTOM, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(messages.Approved))
            {
                return false;
            }

            return string.Equals(method, CheckoutSettings.PAYMENT_METHOD_LINK, StringComparison.Ordinal)
                ? !string.IsNullOrWhiteSpace(messages.Denied)
                : !string.IsNullOrWhiteSpace(messages.Expired);
        }

        private static bool IsTypeValid(string type)
            => string.IsNullOrWhiteSpace(type)
               || string.Equals(type, CheckoutSettings.TYPE_DIGITAL_GOODS, StringComparison.Ordinal)
               || string.Equals(type, CheckoutSettings.TYPE_PHYSICAL_GOODS, StringComparison.Ordinal);

        private static bool IsNotificationScopeValid(JToken scope)
        {
            if (scope == null || scope.Type == JTokenType.Null)
            {
                return true;
            }

            if (scope.Type != JTokenType.String)
            {
                return false;
            }

            var value = scope.Value<string>();
            return string.Equals(value, CheckoutSettings.NOTIFICATION_SCOPE_UNTIL_24H, StringComparison.Ordinal)
                   || string.Equals(value, CheckoutSettings.NOTIFICATION_SCOPE_IN_BLOCK, StringComparison.Ordinal);
        }

        private static string ResolveNotificationScope(CheckoutSettings settings)
        {
            var scope = settings.NotificationScope;
            if (scope != null && scope.Type == JTokenType.String
                && string.Equals(scope.Value<string>(), CheckoutSettings.NOTIFICATION_SCOPE_IN_BLOCK, StringComparison.Ordinal))
            {
                return CheckoutSettings.NOTIFICATION_SCOPE_IN_BLOCK;
            }

            return CheckoutSettings.NOTIFICATION_SCOPE_UNTIL_24H;
        }

        private static PaymentCheckoutRequest BuildRequest(CheckoutSettings settings, PaymentMethodSettings[] methods, IReadOnlyList<string> requestMethods, IReadOnlyList<PaymentProductItem> items, string channel, string paymentKey, IContext context)
        {
            var checkoutItems = new PaymentCheckoutItem[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                checkoutItems[i] = new PaymentCheckoutItem
                {
                    Description = items[i].Description,
                    Quantity = items[i].Quantity,
                    Amount = items[i].Amount
                };
            }

            return new PaymentCheckoutRequest
            {
                ContractVersion = 1,
                IdempotencyKey = paymentKey,
                ContactIdentity = context.UserIdentity?.ToString(),
                Channel = channel,
                BlockId = context.GetCurrentStateId(),
                MerchantId = settings.Merchant,
                Currency = settings.Currency,
                Items = checkoutItems,
                PaymentMethods = ToStringArray(requestMethods),
                ProductType = MapProductType(settings.Type),
                LinkMessages = BuildStatusMessages(methods, CheckoutSettings.PAYMENT_METHOD_LINK),
                PixMessages = BuildStatusMessages(methods, CheckoutSettings.PAYMENT_METHOD_PIX)
            };
        }

        private static bool TryReadResult(Command response, IReadOnlyList<string> requestMethods, out PaymentCheckoutResult result, out string errorCode)
        {
            result = null;
            errorCode = null;

            if (response == null)
            {
                errorCode = CheckoutConstants.ERROR_DEPENDENCY_UNAVAILABLE;
                return false;
            }

            if (response.Status != CommandStatus.Success)
            {
                errorCode = MapFailure(response.Reason);
                return false;
            }

            if (!(response.Resource is PaymentCheckoutResult checkoutResult)
                || (ContainsLink(requestMethods) && string.IsNullOrWhiteSpace(checkoutResult.PaymentLink)))
            {
                errorCode = CheckoutConstants.ERROR_DEPENDENCY_UNAVAILABLE;
                return false;
            }

            if (ContainsPix(requestMethods) && !IsPixValid(checkoutResult.Pix))
            {
                errorCode = CheckoutConstants.ERROR_PIX_CODE_EMPTY;
                return false;
            }

            result = checkoutResult;
            return true;
        }

        private static string MapFailure(Reason reason)
        {
            var description = reason?.Description;
            return !string.IsNullOrWhiteSpace(description) && CheckoutConstants.StableErrorCodes.Contains(description)
                ? description
                : CheckoutConstants.ERROR_DEPENDENCY_UNAVAILABLE;
        }

        private static bool IsPixValid(PaymentCheckoutPix pix)
            => pix != null
               && !string.IsNullOrWhiteSpace(pix.Code)
               && !string.IsNullOrWhiteSpace(pix.MerchantName)
               && !string.IsNullOrWhiteSpace(pix.Key);

        private static List<string> MapMethods(PaymentMethodSettings[] methods)
        {
            var result = new List<string>(methods.Length);
            for (var i = 0; i < methods.Length; i++)
            {
                result.Add(MapMethod(methods[i].PaymentMethod));
            }

            return result;
        }

        private static string MapMethod(string method)
            => string.Equals(method, CheckoutSettings.PAYMENT_METHOD_LINK, StringComparison.Ordinal)
                ? PaymentCheckoutRequest.PAYMENT_METHOD_PAYMENT_LINK
                : PaymentCheckoutRequest.PAYMENT_METHOD_PIX;

        private static bool ContainsPix(IReadOnlyList<string> requestMethods)
            => Contains(requestMethods, PaymentCheckoutRequest.PAYMENT_METHOD_PIX);

        private static bool ContainsLink(IReadOnlyList<string> requestMethods)
            => Contains(requestMethods, PaymentCheckoutRequest.PAYMENT_METHOD_PAYMENT_LINK);

        private static bool Contains(IReadOnlyList<string> list, string value)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string[] ToStringArray(IReadOnlyList<string> list)
        {
            var array = new string[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                array[i] = list[i];
            }

            return array;
        }

        private static string ResolveOrderType(CheckoutSettings settings)
            => string.IsNullOrWhiteSpace(settings.Type) ? CheckoutSettings.TYPE_DIGITAL_GOODS : settings.Type;

        private static string MapProductType(string type)
            => string.Equals(type, CheckoutSettings.TYPE_PHYSICAL_GOODS, StringComparison.Ordinal)
                ? PaymentCheckoutRequest.PRODUCT_TYPE_PHYSICAL
                : PaymentCheckoutRequest.PRODUCT_TYPE_DIGITAL;

        private static PaymentStatusMessages BuildStatusMessages(PaymentMethodSettings[] methods, string settingsMethod)
        {
            for (var i = 0; i < methods.Length; i++)
            {
                if (string.Equals(methods[i].PaymentMethod, settingsMethod, StringComparison.Ordinal))
                {
                    return ToStatusMessages(methods[i].StatusMessages);
                }
            }

            return null;
        }

        private static PaymentStatusMessages ToStatusMessages(PaymentStatusMessagesSettings source)
        {
            if (source == null)
            {
                return null;
            }

            return new PaymentStatusMessages
            {
                Mode = source.Mode,
                Approved = source.Approved,
                Denied = source.Denied,
                Expired = source.Expired
            };
        }
    }
}
