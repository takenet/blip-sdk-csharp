using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Blip.Ai.Bot.Monitoring.Logging.Interface;
using Blip.Ai.Bot.Monitoring.Logging.Models;
using Lime.Protocol;
using Lime.Protocol.Serialization;
using Lime.Protocol.Serialization.Newtonsoft;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Take.Blip.Builder.Actions.Checkout;
using Take.Blip.Builder.Actions.Checkout.Settings;
using Take.Blip.Builder.Hosting;
using Take.Blip.Builder.Models;
using Take.Blip.Client;
using Take.Blip.Client.Extensions;
using Take.Blip.Client.Extensions.Builder.Checkout;
using Takenet.Iris.Messaging.Payment;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentsActionTestsBase : ActionTestsBase
    {
        protected const string StateId = "payment-7d1f";
        protected const string ContactIdentity = "5511999990000@wa.gw.msging.net";
        protected const string WhatsAppDomain = "wa.gw.msging.net";
        protected const string MerchantId = "d4a8f1e2-6b3c-4c9d-a7e5-1f2b3c4d5e6f";
        protected const string PurchaseId = "0b6e2c8f-91a4-4f3d-8e2b-5c7d9a1e3f60";
        protected const string CardId = "9f3e1c2a-7b4d-4e8f-a1b2-c3d4e5f60718";
        protected const string ExistingPaymentKey = "6f0c2b1e9a514d8e8f0e3b7a2c9d1e44";
        protected const string ButtonReplyMetadata = "#wa.interactive.button_reply.id";

        public PaymentsActionTestsBase()
        {
            Sender = Substitute.For<ISender>();
            CheckoutExtension = Substitute.For<ICheckoutExtension>();
            Configuration = Substitute.For<IConfiguration>();
            BlipLogger = Substitute.For<IBlipLogger>();

            Configuration.ProcessCommandMetadatasToInsert.Returns(new Dictionary<string, string>
            {
                { "#envelope.sendToServerRequired", "true" }
            });

            InputContext = new Dictionary<string, object> { { "current-state-id", StateId } };
            Context.InputContext.Returns(InputContext);
            Context.UserIdentity.Returns(Identity.Parse(ContactIdentity));

            Context.When(c => c.SetVariableAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan>()))
                .Do(ci =>
                {
                    SetVariables[ci.ArgAt<string>(0)] = ci.ArgAt<string>(1);
                    SetExpirations[ci.ArgAt<string>(0)] = ci.ArgAt<TimeSpan>(3);
                });
            Context.When(c => c.DeleteVariableAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()))
                .Do(ci => DeletedVariables.Add(ci.ArgAt<string>(0)));

            Sender.When(s => s.SendMessageAsync(Arg.Any<Message>(), Arg.Any<CancellationToken>()))
                .Do(ci => SentMessages.Add(ci.ArgAt<Message>(0)));

            CheckoutExtension.When(e => e.CreatePaymentCheckoutAsync(
                    Arg.Any<PaymentCheckoutRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>()))
                .Do(ci =>
                {
                    LastRequest = ci.ArgAt<PaymentCheckoutRequest>(0);
                    LastCommandMetadata = ci.ArgAt<IDictionary<string, string>>(1);
                });

            CheckoutExtension.When(e => e.GetCustomerLastCardAsync(
                    Arg.Any<CustomerLastCardRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>()))
                .Do(ci =>
                {
                    LastCardRequest = ci.ArgAt<CustomerLastCardRequest>(0);
                    LastCommandMetadata = ci.ArgAt<IDictionary<string, string>>(1);
                });
            CheckoutExtension.When(e => e.PayWithSavedCardAsync(
                    Arg.Any<SavedCardPaymentRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>()))
                .Do(ci =>
                {
                    SavedCardRequests.Add(ci.ArgAt<SavedCardPaymentRequest>(0));
                    LastCommandMetadata = ci.ArgAt<IDictionary<string, string>>(1);
                });
            CheckoutExtension.When(e => e.DeletePaymentNotificationAsync(
                    Arg.Any<string>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>()))
                .Do(ci =>
                {
                    DeletedNotifications.Add(ci.ArgAt<string>(0));
                    LastCommandMetadata = ci.ArgAt<IDictionary<string, string>>(1);
                });

            BlipLogger.When(l => l.ActionExecution(Arg.Any<LogInput>()))
                .Do(ci => ActionLogs.Add(ci.ArgAt<LogInput>(0)));

            SetContactDomain(WhatsAppDomain);
        }

        protected ISender Sender { get; }

        protected ICheckoutExtension CheckoutExtension { get; }

        protected IConfiguration Configuration { get; }

        protected IBlipLogger BlipLogger { get; }

        protected IDictionary<string, object> InputContext { get; }

        protected Dictionary<string, string> SetVariables { get; } = new Dictionary<string, string>();

        protected Dictionary<string, TimeSpan> SetExpirations { get; } = new Dictionary<string, TimeSpan>();

        protected List<string> DeletedVariables { get; } = new List<string>();

        protected List<Message> SentMessages { get; } = new List<Message>();

        protected List<LogInput> ActionLogs { get; } = new List<LogInput>();

        protected PaymentCheckoutRequest LastRequest { get; private set; }

        protected CustomerLastCardRequest LastCardRequest { get; private set; }

        protected List<SavedCardPaymentRequest> SavedCardRequests { get; } = new List<SavedCardPaymentRequest>();

        protected List<string> DeletedNotifications { get; } = new List<string>();

        protected IDictionary<string, string> LastCommandMetadata { get; private set; }

        protected CheckoutAction GetTarget()
        {
            return new CheckoutAction(CheckoutExtension, Sender, Configuration, BlipLogger);
        }

        protected CheckoutAction GetTarget(TimeSpan commandTimeout)
        {
            return new CheckoutAction(CheckoutExtension, Sender, Configuration, BlipLogger, commandTimeout);
        }

        protected async Task AssertNoCommandSentAsync()
        {
            await CheckoutExtension.DidNotReceive().CreatePaymentCheckoutAsync(
                Arg.Any<PaymentCheckoutRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>());
        }

        protected static PaymentCheckoutResult ReadResultFixture()
        {
            return FixtureLoader.ReadObject("PaymentCheckoutResult.full.json").ToObject<PaymentCheckoutResult>();
        }

        protected static JObject SerializeDocument(Document document)
        {
            var serializer = new DocumentSerializer(new DocumentTypeResolver().WithBlipDocuments());
            return JObject.Parse(serializer.Serialize(document));
        }

        protected void SetContactDomain(string domain, IDictionary<string, string> metadata = null)
        {
            SetInputMessage(domain, new Lime.Messaging.Contents.PlainText { Text = "start" }, metadata, EnvelopeId.NewId());
        }

        protected void SetInputText(string text, string messageId = "wamid.input-1")
        {
            SetInputMessage(WhatsAppDomain, new Lime.Messaging.Contents.PlainText { Text = text }, null, messageId);
        }

        protected void SetInputButton(string buttonId, string messageId = "wamid.input-1", string title = "Cart\u00e3o final 1234")
        {
            var metadata = new Dictionary<string, string> { { ButtonReplyMetadata, buttonId } };
            SetInputMessage(WhatsAppDomain, new Lime.Messaging.Contents.PlainText { Text = title }, metadata, messageId);
        }

        protected void SetInputMessage(string domain, Document content, IDictionary<string, string> metadata, string messageId)
        {
            var from = new Node("5511999990000", domain, null);
            var message = new Message
            {
                Id = messageId,
                From = from,
                To = OwnerIdentity.ToNode(),
                Content = content,
                Metadata = metadata
            };

            var input = new LazyInput(
                message,
                UserIdentity,
                new BuilderConfiguration(),
                new DocumentSerializer(new DocumentTypeResolver()),
                new EnvelopeSerializer(new DocumentTypeResolver()),
                null,
                CancellationToken);

            Context.Input.Returns(input);
        }

        protected void SetPaymentKey(string key)
        {
            Context.GetVariableAsync(CheckoutConstants.PAYMENT_KEY_VARIABLE, Arg.Any<CancellationToken>())
                .Returns(key);
        }

        protected void SetVariable(string name, string value)
        {
            Context.GetVariableAsync(name, Arg.Any<CancellationToken>()).Returns(value);
        }

        protected void SetPending(string cardId = CardId, string purchaseId = PurchaseId)
        {
            SetVariable("paymentPending", "{\"purchaseId\":\"" + purchaseId + "\",\"cardId\":\"" + cardId + "\",\"cardLastFourDigits\":\"1234\"}");
        }

        protected void SetNotice(string purchaseId = PurchaseId)
        {
            SetVariable("paymentNotice", "{\"purchaseId\":\"" + purchaseId + "\"}");
        }

        protected void SetPreviousOutput(string status, bool awaitInput = true)
        {
            SetVariable(CheckoutConstants.DEFAULT_OUTPUT_VARIABLE, new JObject
            {
                ["status"] = status,
                ["awaitInput"] = awaitInput,
                ["checkoutId"] = PurchaseId,
                ["referenceId"] = "0b6e2c8f91a44f3d8e2b5c7d9a1e3f60",
                ["errorCode"] = null
            }.ToString());
        }

        protected void SetupLastCard(bool? hasCard = true, string id = CardId, string lastFourDigits = "1234")
        {
            SetupLastCardResponse(new Command(EnvelopeId.NewId())
            {
                Status = CommandStatus.Success,
                Resource = new CustomerLastCardResult { ContractVersion = 1, HasCard = hasCard, Id = id, LastFourDigits = lastFourDigits }
            });
        }

        protected void SetupLastCardResponse(Command response)
        {
            CheckoutExtension.GetCustomerLastCardAsync(
                    Arg.Any<CustomerLastCardRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns(response);
        }

        protected void SetupLastCardException(Exception exception)
        {
            CheckoutExtension.GetCustomerLastCardAsync(
                    Arg.Any<CustomerLastCardRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns<Command>(_ => throw exception);
        }

        protected void SetupSavedCard(CommandStatus status = CommandStatus.Success, Reason reason = null, Document resource = null)
        {
            SetupSavedCardResponse(new Command(EnvelopeId.NewId())
            {
                Status = status,
                Reason = reason,
                Resource = status == CommandStatus.Success
                    ? resource ?? new SavedCardPaymentResult { ContractVersion = 1, PurchaseId = PurchaseId, Status = SavedCardPaymentResult.STATUS_PROCESSING }
                    : null
            });
        }

        protected void SetupSavedCardResponse(Command response)
        {
            CheckoutExtension.PayWithSavedCardAsync(
                    Arg.Any<SavedCardPaymentRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns(response);
        }

        protected void SetupDeleteResponse(Command response)
        {
            CheckoutExtension.DeletePaymentNotificationAsync(
                    Arg.Any<string>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns(response);
        }

        protected void SetupDeleteException(Exception exception)
        {
            CheckoutExtension.DeletePaymentNotificationAsync(
                    Arg.Any<string>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns<Command>(_ => throw exception);
        }

        protected async Task AssertNoPaymentCommandSentAsync()
        {
            await AssertNoCommandSentAsync();
            await CheckoutExtension.DidNotReceiveWithAnyArgs().GetCustomerLastCardAsync(default, default, default);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().PayWithSavedCardAsync(default, default, default);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
        }

        protected static CheckoutSettings BuildExitSettings(JToken notificationScope = null)
        {
            var settings = BuildSettings(methods: LinkAndPixMethods(), notificationScope: notificationScope);
            settings.SavedCardOffer = true;
            settings.ProcessSavedCardResponse = true;
            return settings;
        }

        protected static CheckoutSettings BuildOwnSettings(PaymentMethodSettings[] methods = null, string referenceId = "A-77", JToken products = null)
        {
            return new CheckoutSettings
            {
                ProcessSavedCardResponse = false,
                Provider = CheckoutSettings.PROVIDER_OWN,
                ReferenceId = referenceId,
                Currency = CheckoutSettings.CURRENCY_BRL,
                Type = CheckoutSettings.TYPE_PHYSICAL_GOODS,
                Message = "Your order details:",
                Products = products ?? DefaultProducts(),
                PaymentMethods = methods ?? new[] { OwnPix() },
                OutputVariable = CheckoutConstants.DEFAULT_OUTPUT_VARIABLE
            };
        }

        protected static PaymentMethodSettings OwnLink(string link = "https://store.example/pay/123")
            => new PaymentMethodSettings { PaymentMethod = CheckoutSettings.PAYMENT_METHOD_LINK, PaymentLink = link };

        protected static PaymentMethodSettings OwnPix(string keyType = "email", string key = "store@example.com", string businessName = "Store A", string code = "00020126580014br.gov.bcb.pix0136synthetic")
            => new PaymentMethodSettings
            {
                PaymentMethod = CheckoutSettings.PAYMENT_METHOD_PIX,
                BusinessName = businessName,
                PixKeyType = keyType,
                PixKey = key,
                PixCode = code
            };

        protected static PaymentMethodSettings OwnBankSlip(string code = "23793.38128 60000.000003 00000.000400 1 84340000012345")
            => new PaymentMethodSettings { PaymentMethod = CheckoutSettings.PAYMENT_METHOD_BANK_SLIP, BankSlipCode = code };

        protected void SetupCheckoutResult(PaymentCheckoutResult result, CommandStatus status = CommandStatus.Success, Reason reason = null)
        {
            var response = new Command(EnvelopeId.NewId())
            {
                Status = status,
                Reason = reason,
                Resource = result
            };
            SetupCheckoutResponse(response);
        }

        protected void SetupCheckoutResponse(Command response)
        {
            CheckoutExtension.CreatePaymentCheckoutAsync(
                    Arg.Any<PaymentCheckoutRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns(response);
        }

        protected void SetupCheckoutException(Exception exception)
        {
            CheckoutExtension.CreatePaymentCheckoutAsync(
                    Arg.Any<PaymentCheckoutRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns<Command>(_ => throw exception);
        }

        protected static PaymentCheckoutResult BuildResult(bool withPix = true, bool withLink = true)
        {
            return new PaymentCheckoutResult
            {
                ContractVersion = 1,
                CheckoutId = "0b6e2c8f-91a4-4f3d-8e2b-5c7d9a1e3f60",
                ReferenceId = "0b6e2c8f91a44f3d8e2b5c7d9a1e3f60",
                Status = PaymentCheckoutResult.STATUS_CREATED,
                PaymentLink = withLink ? "https://payment.example/checkout" : null,
                Pix = withPix
                    ? new PaymentCheckoutPix
                    {
                        Code = "000201...",
                        ExpiresAt = "2026-12-01T12:00:00Z",
                        MerchantName = "Store A",
                        Key = "12345678000199"
                    }
                    : null
            };
        }

        protected static CheckoutSettings BuildSettings(
            string provider = CheckoutSettings.PROVIDER_CHECKOUT,
            JToken products = null,
            PaymentMethodSettings[] methods = null,
            JToken notificationScope = null,
            string message = "Your order details:")
        {
            return new CheckoutSettings
            {
                ProcessSavedCardResponse = false,
                Provider = provider,
                Merchant = MerchantId,
                Currency = CheckoutSettings.CURRENCY_BRL,
                Type = CheckoutSettings.TYPE_DIGITAL_GOODS,
                Header = string.Empty,
                Message = message,
                Footer = string.Empty,
                Products = products ?? DefaultProducts(),
                PaymentMethods = methods ?? LinkAndPixMethods(),
                OutputVariable = CheckoutConstants.DEFAULT_OUTPUT_VARIABLE,
                NotificationScope = notificationScope
            };
        }

        protected static JToken DefaultProducts()
        {
            return JArray.Parse("[{\"description\":\"T-shirt\",\"quantity\":1,\"amount\":4990}]");
        }

        protected static PaymentMethodSettings[] LinkAndPixMethods()
        {
            return new[]
            {
                new PaymentMethodSettings
                {
                    PaymentMethod = CheckoutSettings.PAYMENT_METHOD_LINK,
                    StatusMessages = new PaymentStatusMessagesSettings { Mode = PaymentStatusMessages.MODE_DEFAULT }
                },
                new PaymentMethodSettings
                {
                    PaymentMethod = CheckoutSettings.PAYMENT_METHOD_PIX,
                    StatusMessages = new PaymentStatusMessagesSettings
                    {
                        Mode = PaymentStatusMessages.MODE_CUSTOM,
                        Approved = "We got your Pix!",
                        Expired = "Your Pix code expired."
                    }
                }
            };
        }

        protected static PaymentMethodSettings[] LinkOnlyMethod()
        {
            return new[]
            {
                new PaymentMethodSettings
                {
                    PaymentMethod = CheckoutSettings.PAYMENT_METHOD_LINK,
                    StatusMessages = new PaymentStatusMessagesSettings { Mode = PaymentStatusMessages.MODE_DEFAULT }
                }
            };
        }

        protected static PaymentMethodSettings[] PixOnlyMethod()
        {
            return new[]
            {
                new PaymentMethodSettings
                {
                    PaymentMethod = CheckoutSettings.PAYMENT_METHOD_PIX,
                    StatusMessages = new PaymentStatusMessagesSettings
                    {
                        Mode = PaymentStatusMessages.MODE_CUSTOM,
                        Approved = "ok",
                        Expired = "expired"
                    }
                }
            };
        }

        protected JObject GetOutput(string variable = CheckoutConstants.DEFAULT_OUTPUT_VARIABLE)
        {
            return SetVariables.TryGetValue(variable, out var value) && value != null
                ? JObject.Parse(value)
                : null;
        }
    }
}
