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
            var from = new Node("5511999990000", domain, null);
            var message = new Message
            {
                Id = EnvelopeId.NewId(),
                From = from,
                To = OwnerIdentity.ToNode(),
                Content = new Lime.Messaging.Contents.PlainText { Text = "start" },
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
