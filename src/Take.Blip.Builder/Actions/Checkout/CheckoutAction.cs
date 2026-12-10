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
    /// Represents the Payments action. With the Checkout provider it validates the block, asks the payment application to
    /// create a checkout through the Iris server, offers the saved card on WhatsApp, sends the order to the contact and
    /// writes the result to the output variable; on the block exit it handles the saved card buttons, by id only, and
    /// tells the payment application when the contact leaves a block configured to notify only inside it. With the own
    /// provider it builds the order from the block settings, without any command. It never lets an exception escape:
    /// any failure becomes an error output.
    /// </summary>
    public class CheckoutAction : ActionBase<CheckoutSettings>
    {
        private const string ACTION_TYPE = "Payments";
        private const int MAX_BODY_LENGTH = 1024;
        private const int LAST_FOUR_DIGITS_LENGTH = 4;
        private const string GENERATED_REFERENCE_PREFIX = "REF";
        private const string OUTPUT_STATUS = "status";
        private const string OUTPUT_AWAIT_INPUT = "awaitInput";
        private const string OUTPUT_CHECKOUT_ID = "checkoutId";
        private const string OUTPUT_REFERENCE_ID = "referenceId";
        private const string OUTPUT_ERROR_CODE = "errorCode";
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
                    await ProcessExitAsync(context, settings, outputVariable, cancellationToken);
                    return;
                }

                await ProcessEntryAsync(context, settings, outputVariable, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                await WriteErrorAsync(context, outputVariable, CheckoutConstants.ERROR_DEPENDENCY_UNAVAILABLE, cancellationToken);
                LogCommandOutcome(context, CheckoutConstants.PAYMENT_LINK_URI, CommandMethod.Set, stopwatch, CheckoutConstants.ERROR_DEPENDENCY_UNAVAILABLE);
            }
        }

        private async Task ProcessEntryAsync(IContext context, CheckoutSettings settings, string outputVariable, CancellationToken cancellationToken)
        {
            var block = await ValidateBlockAsync(context, settings, outputVariable, cancellationToken);
            if (block == null)
            {
                return;
            }

            if (PaymentSettingsValidator.IsOwnProvider(settings))
            {
                await SendOwnProviderOrderAsync(context, block, cancellationToken);
                return;
            }

            await SendCheckoutOrderAsync(context, block, true, cancellationToken);
        }

        private async Task<ValidatedBlock> ValidateBlockAsync(IContext context, CheckoutSettings settings, string outputVariable, CancellationToken cancellationToken)
        {
            if (!PaymentSettingsValidator.TryValidate(settings, out var methods, out var items))
            {
                await WriteErrorAsync(context, outputVariable, CheckoutConstants.ERROR_INVALID_SETTINGS, cancellationToken);
                return null;
            }

            var channel = PaymentChannelResolver.Resolve(context);
            var isWhatsApp = string.Equals(channel, PaymentCheckoutRequest.CHANNEL_WHATSAPP, StringComparison.Ordinal);
            if (!isWhatsApp && (methods.Length > 1 || !IsLinkMethod(methods[0])))
            {
                await WriteErrorAsync(context, outputVariable, CheckoutConstants.ERROR_CHANNEL_NOT_SUPPORTED, cancellationToken);
                return null;
            }

            return new ValidatedBlock(settings, methods, items, channel, isWhatsApp, outputVariable);
        }

        private async Task SendOwnProviderOrderAsync(IContext context, ValidatedBlock block, CancellationToken cancellationToken)
        {
            var referenceId = string.IsNullOrWhiteSpace(block.Settings.ReferenceId)
                ? GENERATED_REFERENCE_PREFIX + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture)
                : block.Settings.ReferenceId;

            var link = block.IsWhatsApp ? null : block.Methods[0].PaymentLink.Trim();
            await SendOrderAsync(context, block, PaymentOrderDetailsFactory.CreateOwnProviderPaymentSettings(block.Methods), referenceId, link, cancellationToken);
            await context.SetVariableAsync(block.OutputVariable, BuildOutput(CheckoutConstants.STATUS_SENT, false, null, referenceId, null), cancellationToken);
            await context.DeleteVariableAsync(CheckoutConstants.PAYMENT_KEY_VARIABLE, cancellationToken);
        }

        private async Task SendCheckoutOrderAsync(IContext context, ValidatedBlock block, bool isEntry, CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            var requestMethods = MapMethods(block.Methods);
            var paymentKey = await GetOrCreatePaymentKeyAsync(context, cancellationToken);
            var request = BuildRequest(block, requestMethods, paymentKey, context);
            var metadata = _configuration.ProcessCommandMetadatasToInsert;
            var response = await SendWithTimeoutAsync(token => _checkoutExtension.CreatePaymentCheckoutAsync(request, metadata, token), cancellationToken);

            if (!TryReadResult(response, requestMethods, out var result, out var errorCode))
            {
                await WriteErrorAsync(context, block.OutputVariable, errorCode, cancellationToken);
                LogCommandOutcome(context, CheckoutConstants.PAYMENT_LINK_URI, CommandMethod.Set, stopwatch, errorCode);
                return;
            }

            if (isEntry && ShouldOfferSavedCard(block) && await TryOfferSavedCardAsync(context, block, paymentKey, result, cancellationToken))
            {
                LogCommandOutcome(context, CheckoutConstants.PAYMENT_LINK_URI, CommandMethod.Set, stopwatch, CheckoutConstants.STATUS_WAITING);
                return;
            }

            var paymentSettings = PaymentOrderDetailsFactory.CreateCheckoutPaymentSettings(requestMethods, result);
            await SendOrderAsync(context, block, paymentSettings, result.ReferenceId, result.PaymentLink, cancellationToken);
            await WriteSentAsync(context, block, paymentKey, result, isEntry, cancellationToken);
            LogCommandOutcome(context, CheckoutConstants.PAYMENT_LINK_URI, CommandMethod.Set, stopwatch, CheckoutConstants.STATUS_SENT);
        }

        private async Task<bool> TryOfferSavedCardAsync(IContext context, ValidatedBlock block, string paymentKey, PaymentCheckoutResult result, CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            var request = new CustomerLastCardRequest { ContractVersion = 1, PurchaseId = result.CheckoutId };
            var metadata = _configuration.ProcessCommandMetadatasToInsert;
            var response = await TrySendWithTimeoutAsync(token => _checkoutExtension.GetCustomerLastCardAsync(request, metadata, token), cancellationToken);
            LogCommandOutcome(context, CheckoutConstants.CUSTOMER_LAST_CARD_URI, CommandMethod.Set, stopwatch, ClassifyOutcome(response));

            if (!TryReadLastCard(response, out var card))
            {
                return false;
            }

            var pending = PaymentStateVariables.SerializePending(result.CheckoutId, card.Id, card.LastFourDigits);
            await context.SetVariableAsync(CheckoutConstants.PAYMENT_PENDING_VARIABLE, pending, cancellationToken, CheckoutConstants.PendingExpiration);
            await context.SetVariableAsync(CheckoutConstants.PAYMENT_KEY_VARIABLE, paymentKey, cancellationToken, CheckoutConstants.PendingExpiration);
            await SendContentAsync(context, SavedCardOfferFactory.Create(block.Items, card.Id, card.LastFourDigits), cancellationToken);
            var output = BuildOutput(CheckoutConstants.STATUS_WAITING, true, result.CheckoutId, result.ReferenceId, null);
            await context.SetVariableAsync(block.OutputVariable, output, cancellationToken);
            return true;
        }

        private async Task ProcessExitAsync(IContext context, CheckoutSettings settings, string outputVariable, CancellationToken cancellationToken)
        {
            if (PaymentSettingsValidator.IsOwnProvider(settings))
            {
                await WriteFreeTextAsync(context, outputVariable, cancellationToken);
                return;
            }

            var inBlock = PaymentSettingsValidator.IsCheckoutInBlock(settings);
            var pending = await context.GetVariableAsync(CheckoutConstants.PAYMENT_PENDING_VARIABLE, cancellationToken);
            if (PaymentStateVariables.TryReadPending(pending, out var purchaseId, out var cardId))
            {
                await ProcessSavedCardAnswerAsync(context, settings, outputVariable, purchaseId, cardId, cancellationToken);
                return;
            }

            if (inBlock)
            {
                var notice = await context.GetVariableAsync(CheckoutConstants.PAYMENT_NOTICE_VARIABLE, cancellationToken);
                if (PaymentStateVariables.TryReadNotice(notice, out var noticePurchaseId))
                {
                    await LeaveBlockAsync(context, outputVariable, noticePurchaseId, cancellationToken);
                    return;
                }
            }

            await WriteFreeTextAsync(context, outputVariable, cancellationToken);
        }

        private async Task ProcessSavedCardAnswerAsync(IContext context, CheckoutSettings settings, string outputVariable, string purchaseId, string cardId, CancellationToken cancellationToken)
        {
            var buttonId = ButtonReplyReader.Read(context.Input.Message);
            if (string.Equals(buttonId, CheckoutConstants.PAY_ONE_CLICK_BUTTON_PREFIX + cardId, StringComparison.Ordinal))
            {
                await PayWithSavedCardAsync(context, settings, outputVariable, purchaseId, cardId, cancellationToken);
                return;
            }

            if (string.Equals(buttonId, CheckoutConstants.ACCESS_PAYMENT_LINK_BUTTON, StringComparison.Ordinal))
            {
                var block = await ValidateBlockAsync(context, settings, outputVariable, cancellationToken);
                if (block != null)
                {
                    await SendCheckoutOrderAsync(context, block, false, cancellationToken);
                }

                return;
            }

            if (PaymentSettingsValidator.IsCheckoutInBlock(settings))
            {
                await DeleteNotificationAsync(context, purchaseId, cancellationToken);
            }

            await WriteFreeTextAsync(context, outputVariable, cancellationToken);
        }

        private async Task PayWithSavedCardAsync(IContext context, CheckoutSettings settings, string outputVariable, string purchaseId, string cardId, CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            var request = new SavedCardPaymentRequest
            {
                ContractVersion = 1,
                PurchaseId = purchaseId,
                CardId = cardId,
                IdempotencyKey = SavedCardIdempotencyKey.Create(purchaseId, context.Input.Message?.Id)
            };
            var metadata = _configuration.ProcessCommandMetadatasToInsert;
            var response = await TrySendWithTimeoutAsync(token => _checkoutExtension.PayWithSavedCardAsync(request, metadata, token), cancellationToken);
            var outcome = response?.Status == CommandStatus.Success && !(response.Resource is SavedCardPaymentResult)
                ? CheckoutConstants.ERROR_DEPENDENCY_UNAVAILABLE
                : ClassifyOutcome(response);
            LogCommandOutcome(context, CheckoutConstants.SAVED_CARD_URI, CommandMethod.Set, stopwatch, outcome);

            if (!string.Equals(outcome, CheckoutConstants.OUTCOME_SUCCESS, StringComparison.Ordinal))
            {
                await WriteErrorAsync(context, outputVariable, outcome, cancellationToken);
                return;
            }

            var inBlock = PaymentSettingsValidator.IsCheckoutInBlock(settings);
            var previous = PaymentStateVariables.ReadOutput(await context.GetVariableAsync(outputVariable, cancellationToken));
            var referenceId = PaymentStateVariables.ReadString(previous, OUTPUT_REFERENCE_ID);
            var output = BuildOutput(CheckoutConstants.STATUS_CARD_PAYMENT_REQUESTED, inBlock, purchaseId, referenceId, null);
            await context.SetVariableAsync(outputVariable, output, cancellationToken);

            if (inBlock)
            {
                var paymentKey = await GetOrCreatePaymentKeyAsync(context, cancellationToken);
                await KeepWaitingAsync(context, paymentKey, purchaseId, cancellationToken);
                return;
            }

            await DeleteStateVariablesAsync(context, cancellationToken);
        }

        private async Task LeaveBlockAsync(IContext context, string outputVariable, string purchaseId, CancellationToken cancellationToken)
        {
            await DeleteNotificationAsync(context, purchaseId, cancellationToken);

            var previous = PaymentStateVariables.ReadOutput(await context.GetVariableAsync(outputVariable, cancellationToken));
            var status = PaymentStateVariables.ReadString(previous, OUTPUT_STATUS);
            if (!string.Equals(status, CheckoutConstants.STATUS_CARD_PAYMENT_REQUESTED, StringComparison.Ordinal))
            {
                status = CheckoutConstants.STATUS_SENT;
            }

            var checkoutId = PaymentStateVariables.ReadString(previous, OUTPUT_CHECKOUT_ID) ?? purchaseId;
            var referenceId = PaymentStateVariables.ReadString(previous, OUTPUT_REFERENCE_ID);
            await context.SetVariableAsync(outputVariable, BuildOutput(status, false, checkoutId, referenceId, null), cancellationToken);
            await context.DeleteVariableAsync(CheckoutConstants.PAYMENT_NOTICE_VARIABLE, cancellationToken);
            await context.DeleteVariableAsync(CheckoutConstants.PAYMENT_KEY_VARIABLE, cancellationToken);
        }

        private async Task DeleteNotificationAsync(IContext context, string purchaseId, CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            var metadata = _configuration.ProcessCommandMetadatasToInsert;
            var response = await TrySendWithTimeoutAsync(token => _checkoutExtension.DeletePaymentNotificationAsync(purchaseId, metadata, token), cancellationToken);
            LogCommandOutcome(context, CheckoutConstants.PAYMENT_NOTIFICATION_URI_TEMPLATE, CommandMethod.Delete, stopwatch, ClassifyOutcome(response));
        }

        private async Task SendOrderAsync(IContext context, ValidatedBlock block, IReadOnlyList<JsonDocument> paymentSettings, string referenceId, string link, CancellationToken cancellationToken)
        {
            Document content;
            if (block.IsWhatsApp)
            {
                content = PaymentOrderDetailsFactory.Create(block.Settings, ResolveOrderType(block.Settings), referenceId, paymentSettings, block.Items);
            }
            else
            {
                content = new Lime.Messaging.Contents.WebLink
                {
                    Text = TextLimiter.Truncate(block.Settings.Message, MAX_BODY_LENGTH),
                    Uri = new Uri(link)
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

        private async Task<Command> SendWithTimeoutAsync(Func<CancellationToken, Task<Command>> send, CancellationToken cancellationToken)
        {
            using (var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeoutSource.CancelAfter(_commandTimeout);
                return await send(timeoutSource.Token);
            }
        }

        private async Task<Command> TrySendWithTimeoutAsync(Func<CancellationToken, Task<Command>> send, CancellationToken cancellationToken)
        {
            try
            {
                return await SendWithTimeoutAsync(send, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                // Timeout and transport errors are classified by the caller like a command without response.
                return null;
            }
        }

        private async Task WriteSentAsync(IContext context, ValidatedBlock block, string paymentKey, PaymentCheckoutResult result, bool isEntry, CancellationToken cancellationToken)
        {
            var inBlock = PaymentSettingsValidator.IsCheckoutInBlock(block.Settings);
            var output = BuildOutput(CheckoutConstants.STATUS_SENT, inBlock, result.CheckoutId, result.ReferenceId, null);
            await context.SetVariableAsync(block.OutputVariable, output, cancellationToken);

            if (inBlock)
            {
                await KeepWaitingAsync(context, paymentKey, result.CheckoutId, cancellationToken, !isEntry);
            }
            else if (isEntry)
            {
                await context.DeleteVariableAsync(CheckoutConstants.PAYMENT_KEY_VARIABLE, cancellationToken);
            }
            else
            {
                await DeleteStateVariablesAsync(context, cancellationToken);
            }
        }

        private static async Task KeepWaitingAsync(IContext context, string paymentKey, string purchaseId, CancellationToken cancellationToken, bool deletePending = true)
        {
            await context.SetVariableAsync(CheckoutConstants.PAYMENT_KEY_VARIABLE, paymentKey, cancellationToken, CheckoutConstants.NoticeExpiration);
            await context.SetVariableAsync(CheckoutConstants.PAYMENT_NOTICE_VARIABLE, PaymentStateVariables.SerializeNotice(purchaseId), cancellationToken, CheckoutConstants.NoticeExpiration);
            if (deletePending)
            {
                await context.DeleteVariableAsync(CheckoutConstants.PAYMENT_PENDING_VARIABLE, cancellationToken);
            }
        }

        private static async Task WriteFreeTextAsync(IContext context, string outputVariable, CancellationToken cancellationToken)
        {
            var output = BuildOutput(CheckoutConstants.STATUS_FREE_TEXT, false, null, null, null);
            await context.SetVariableAsync(outputVariable, output, cancellationToken);
            await DeleteStateVariablesAsync(context, cancellationToken);
        }

        private static async Task WriteErrorAsync(IContext context, string outputVariable, string errorCode, CancellationToken cancellationToken)
        {
            var output = BuildOutput(CheckoutConstants.STATUS_ERROR, false, null, null, errorCode);
            await context.SetVariableAsync(outputVariable, output, cancellationToken);
            await DeleteStateVariablesAsync(context, cancellationToken);
        }

        private static async Task DeleteStateVariablesAsync(IContext context, CancellationToken cancellationToken)
        {
            await context.DeleteVariableAsync(CheckoutConstants.PAYMENT_PENDING_VARIABLE, cancellationToken);
            await context.DeleteVariableAsync(CheckoutConstants.PAYMENT_KEY_VARIABLE, cancellationToken);
            await context.DeleteVariableAsync(CheckoutConstants.PAYMENT_NOTICE_VARIABLE, cancellationToken);
        }

        private void LogCommandOutcome(IContext context, string uri, CommandMethod method, Stopwatch stopwatch, string outcome)
        {
            var logData = new JObject
            {
                ["uri"] = uri,
                ["method"] = method.ToString(),
                ["status"] = outcome,
                ["elapsedMilliseconds"] = stopwatch.ElapsedMilliseconds
            };

            this.LogExecution(_blipMonitoringLogger, context, logData);
        }

        private static string ClassifyOutcome(Command response)
        {
            if (response == null)
            {
                return CheckoutConstants.ERROR_DEPENDENCY_UNAVAILABLE;
            }

            return response.Status == CommandStatus.Success ? CheckoutConstants.OUTCOME_SUCCESS : MapFailure(response.Reason);
        }

        private static bool ShouldOfferSavedCard(ValidatedBlock block)
        {
            if (!block.Settings.SavedCardOffer || !block.IsWhatsApp)
            {
                return false;
            }

            for (var i = 0; i < block.Methods.Length; i++)
            {
                if (IsLinkMethod(block.Methods[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryReadLastCard(Command response, out CustomerLastCardResult card)
        {
            card = null;
            if (response == null
                || response.Status != CommandStatus.Success
                || !(response.Resource is CustomerLastCardResult result)
                || result.HasCard != true
                || string.IsNullOrWhiteSpace(result.Id)
                || !IsLastFourDigits(result.LastFourDigits))
            {
                return false;
            }

            card = result;
            return true;
        }

        private static bool IsLastFourDigits(string value)
        {
            if (value == null || value.Length != LAST_FOUR_DIGITS_LENGTH)
            {
                return false;
            }

            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] < '0' || value[i] > '9')
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsLinkMethod(PaymentMethodSettings method)
            => string.Equals(method.PaymentMethod, CheckoutSettings.PAYMENT_METHOD_LINK, StringComparison.Ordinal);

        private static string ResolveOutputVariable(CheckoutSettings settings)
            => string.IsNullOrWhiteSpace(settings.OutputVariable) ? CheckoutConstants.DEFAULT_OUTPUT_VARIABLE : settings.OutputVariable.Trim();

        private static string BuildOutput(string status, bool awaitInput, string checkoutId, string referenceId, string errorCode)
        {
            var output = new JObject
            {
                [OUTPUT_STATUS] = status,
                [OUTPUT_AWAIT_INPUT] = awaitInput,
                [OUTPUT_CHECKOUT_ID] = checkoutId,
                [OUTPUT_REFERENCE_ID] = referenceId,
                [OUTPUT_ERROR_CODE] = errorCode
            };

            return output.ToString(Formatting.None);
        }

        private static PaymentCheckoutRequest BuildRequest(ValidatedBlock block, IReadOnlyList<string> requestMethods, string paymentKey, IContext context)
        {
            var items = block.Items;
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
                Channel = block.Channel,
                BlockId = context.GetCurrentStateId(),
                MerchantId = block.Settings.Merchant,
                Currency = block.Settings.Currency,
                Items = checkoutItems,
                PaymentMethods = ToStringArray(requestMethods),
                ProductType = MapProductType(block.Settings.Type),
                LinkMessages = BuildStatusMessages(block.Methods, CheckoutSettings.PAYMENT_METHOD_LINK),
                PixMessages = BuildStatusMessages(block.Methods, CheckoutSettings.PAYMENT_METHOD_PIX)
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

        private sealed class ValidatedBlock
        {
            public ValidatedBlock(CheckoutSettings settings, PaymentMethodSettings[] methods, List<PaymentProductItem> items, string channel, bool isWhatsApp, string outputVariable)
            {
                Settings = settings;
                Methods = methods;
                Items = items;
                Channel = channel;
                IsWhatsApp = isWhatsApp;
                OutputVariable = outputVariable;
            }

            public CheckoutSettings Settings { get; }

            public PaymentMethodSettings[] Methods { get; }

            public List<PaymentProductItem> Items { get; }

            public string Channel { get; }

            public bool IsWhatsApp { get; }

            public string OutputVariable { get; }
        }
    }
}
