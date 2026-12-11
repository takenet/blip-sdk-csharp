using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lime.Messaging.Contents;
using Lime.Messaging.Resources;
using Lime.Protocol;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Shouldly;
using SimpleInjector;
using Take.Blip.Builder.Models;
using Input = Take.Blip.Builder.Models.Input;
using Take.Blip.Client.Extensions.Context;
using Takenet.Iris.Messaging.Payment;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentBlockReferenceFlowTests : FlowManagerTestsBase
    {
        private const string FLOW_ID = "payment-reference-flow";
        private const string PAYMENT_STATE_ID = "payment";
        private const string STATE_KEY = "stateId@" + FLOW_ID;
        private const string REFERENCE_FILE = "payment-block-v0.2.json";
        private const string IN_BLOCK_REFERENCE_FILE = "payment-block-v0.2.in-block.json";
        private const string PURCHASE_ID = "0b6e2c8f-91a4-4f3d-8e2b-5c7d9a1e3f60";
        private const string CARD_ID = "9f3e1c2a-7b4d-4e8f-a1b2-c3d4e5f60718";
        private const string PAY_BUTTON = "PAY_ONE_CLICK_" + CARD_ID;
        private const string ACCESS_PAYMENT_LINK_BUTTON = "ACCESS_PAYMENT_LINK";

        private readonly InMemoryContextExtension _contextExtension = new InMemoryContextExtension();
        private readonly List<Message> _sentMessages = new List<Message>();

        public PaymentBlockReferenceFlowTests()
        {
            Message = new Message
            {
                From = Node.Parse("5511999990000@wa.gw.msging.net"),
                To = ApplicationIdentity.ToNode(),
                Content = new PlainText { Text = "hi" },
                Metadata = new Dictionary<string, string>()
            };

            Sender.When(s => s.SendMessageAsync(Arg.Any<Message>(), Arg.Any<CancellationToken>()))
                .Do(ci => _sentMessages.Add(ci.ArgAt<Message>(0)));
        }

        public override Container CreateContainer()
        {
            var container = base.CreateContainer();
            container.RegisterInstance<IServiceProvider>(container);
            container.RegisterSingleton<IContextProvider, ContextProvider>();
            container.RegisterSingleton<IStateManager, StateManager>();
            container.RegisterSingleton<IContextExtension>(() => _contextExtension);
            return container;
        }

        [Fact]
        public void ReferenceBlocksShouldFollowTheContract()
        {
            foreach (var file in new[] { REFERENCE_FILE, IN_BLOCK_REFERENCE_FILE })
            {
                var block = FixtureLoader.ReadObject(file);
                block["stateVersion"].Value<string>().ShouldBe("0.2");
                block.SelectToken("inputActions[0].type").Value<string>().ShouldBe("Payments");
                block.SelectToken("inputActions[0].settings.processSavedCardResponse").Value<bool>().ShouldBeFalse();
                block.SelectToken("inputActions[0].conditions[0].comparison").Value<string>().ShouldBe("notExists");
                block.SelectToken("outputActions[0].type").Value<string>().ShouldBe("Payments");
                block.SelectToken("outputActions[0].settings.processSavedCardResponse").Value<bool>().ShouldBeTrue();
                block.SelectToken("inputActions[0].conditions[0].variable").Value<string>().ShouldBe("paymentKey");
                ((JArray)block.SelectToken("outputActions[0].conditions")).Count.ShouldBe(1);
                JToken.DeepEquals(block.SelectToken("outputActions[0].conditions[0]"), block.SelectToken("input.conditions[0]")).ShouldBeTrue();
                block.SelectToken("input.conditions[0].variable").Value<string>().ShouldBe("payment@awaitInput");
                block.SelectToken("outputs[3].stateId").Value<string>().ShouldBe("fallback");
                block.ToString().ShouldNotContain("ExecuteScript");
                block.ToString().ShouldNotContain("ProcessCommand");
                block.ToString().ShouldNotContain("http");
            }

            FixtureLoader.ReadObject(REFERENCE_FILE).SelectToken("inputActions[0].settings.notificationScope").Value<string>().ShouldBe("until_24h");
            FixtureLoader.ReadObject(IN_BLOCK_REFERENCE_FILE).SelectToken("inputActions[0].settings.notificationScope").Value<string>().ShouldBe("in_block");
        }

        [Theory]
        [InlineData(REFERENCE_FILE, "2926a45696aa62461bbd44a78156163ca3a97e6eef4b1913104e85d6c3af7497")]
        [InlineData(IN_BLOCK_REFERENCE_FILE, "2551b62730c46dc4e47d3c3afa3b62dd596de05681442eca286eb45aa3d77e0f")]
        public void ReferenceBlocksShouldKeepTheRecordedHash(string file, string expectedSha256)
        {
            // Arrange
            var content = FixtureLoader.ReadText(file).Replace("\r\n", "\n");

            // Act
            string sha256;
            using (var algorithm = SHA256.Create())
            {
                sha256 = BitConverter.ToString(algorithm.ComputeHash(Encoding.UTF8.GetBytes(content))).Replace("-", string.Empty).ToLowerInvariant();
            }

            // Assert
            sha256.ShouldBe(expectedSha256);
        }

        [Fact]
        public void ReferenceBlockOutputsShouldBeInOrder()
        {
            foreach (var file in new[] { REFERENCE_FILE, IN_BLOCK_REFERENCE_FILE })
            {
                // Arrange
                var block = FixtureLoader.ReadObject(file);

                // Act
                var outputs = block.ToObject<State>().Outputs;

                // Assert
                outputs.Length.ShouldBe(4);
                ((JObject)block["outputs"][0]).Properties().Select(property => property.Name).ShouldBe(new[] { "conditions", "stateId" });
                block.SelectToken("outputs[0].conditions[0].values[0]").Type.ShouldBe(JTokenType.String);
                foreach (JObject publishedOutput in (JArray)block["outputs"])
                {
                    publishedOutput.ContainsKey("order").ShouldBeFalse();
                }

                outputs[0].StateId.ShouldBe(PAYMENT_STATE_ID);
                outputs[0].Conditions.Length.ShouldBe(1);
                JObject.FromObject(outputs[0].Conditions[0]).ToString(Formatting.None)
                    .ShouldBe(JObject.FromObject(block.ToObject<State>().Input.Conditions[0]).ToString(Formatting.None));
                outputs[1].StateId.ShouldBe("error-output");
                outputs[1].Conditions[0].Variable.ShouldBe("payment@status");
                outputs[1].Conditions[0].Values.ShouldBe(new[] { "error" });
                outputs[2].StateId.ShouldBe("success-output");
                outputs[2].Conditions[0].Values.ShouldBe(new[] { "sent", "card_payment_requested" });
                outputs[3].StateId.ShouldBe("fallback");
                outputs[3].Conditions.ShouldBeNull();
            }
        }

        [Fact]
        public async Task SentShouldGoToTheSuccessOutput()
        {
            // Arrange
            SetupCheckout(BuildSuccess());

            // Act
            await GetTarget().ProcessInputAsync(Message, BuildFlow(REFERENCE_FILE), CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe("success-output");
            var output = JObject.Parse(_contextExtension.Get("payment"));
            output["status"].Value<string>().ShouldBe("sent");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            _contextExtension.Get("paymentKey").ShouldBeNull();
            await CheckoutExtension.ReceivedWithAnyArgs(1).CreatePaymentCheckoutAsync(default, default, default);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().PayWithSavedCardAsync(default, default, default);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
            _sentMessages.Count.ShouldBe(1);
        }

        [Theory]
        [InlineData(REFERENCE_FILE, true)]
        [InlineData(REFERENCE_FILE, false)]
        [InlineData(IN_BLOCK_REFERENCE_FILE, false)]
        public async Task NoWaitPathShouldMatchThePreviousBlockShape(string referenceFile, bool success)
        {
            // Arrange
            var currentBlock = FixtureLoader.ReadObject(referenceFile);
            var previousBlock = ToPreviousBlockShape(currentBlock);

            // Act
            var current = await RunNoWaitEntryAsync(currentBlock, success);
            var previous = await RunNoWaitEntryAsync(previousBlock, success);

            // Assert
            current.ShouldBe(previous);
            current.ShouldStartWith(success ? "success-output|" : "error-output|");
        }

        [Fact]
        public async Task InBlock_SavedCard_After24Hours_NextMessageGoesToTheDefaultOutput()
        {
            // Arrange
            var flow = await EnterInBlockWithSavedCardOfferAsync();
            await GetTarget().ProcessInputAsync(ButtonMessage(PAY_BUTTON), flow, CancellationToken);
            _contextExtension.AdvanceTime(TimeSpan.FromHours(24));

            // Act
            await GetTarget().ProcessInputAsync(TextMessage("ok"), flow, CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe("fallback");
            var output = JObject.Parse(_contextExtension.Get("payment"));
            output["status"].Value<string>().ShouldBe("free_text");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            await CheckoutExtension.ReceivedWithAnyArgs(1).CreatePaymentCheckoutAsync(default, default, default);
            await CheckoutExtension.ReceivedWithAnyArgs(1).GetCustomerLastCardAsync(default, default, default);
            await CheckoutExtension.ReceivedWithAnyArgs(1).PayWithSavedCardAsync(default, default, default);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
            _contextExtension.Get("paymentKey").ShouldBeNull();
            _contextExtension.Get("paymentNotice").ShouldBeNull();
            _sentMessages.Count.ShouldBe(1);
        }

        [Theory]
        [InlineData(REFERENCE_FILE)]
        [InlineData(IN_BLOCK_REFERENCE_FILE)]
        public async Task SavedCardOffer_After30Minutes_NextMessageGoesToTheDefaultOutput(string referenceFile)
        {
            // Arrange
            SetupCheckout(BuildSuccess());
            SetupLastCard();
            SetupSavedCard();
            SetupDelete();
            var flow = BuildFlow(referenceFile);
            await GetTarget().ProcessInputAsync(Message, flow, CancellationToken);
            JObject.Parse(_contextExtension.Get("payment"))["status"].Value<string>().ShouldBe("waiting");
            _contextExtension.AdvanceTime(TimeSpan.FromMinutes(30));

            // Act
            await GetTarget().ProcessInputAsync(ButtonMessage(PAY_BUTTON), flow, CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe("fallback");
            var output = JObject.Parse(_contextExtension.Get("payment"));
            output["status"].Value<string>().ShouldBe("free_text");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            await CheckoutExtension.ReceivedWithAnyArgs(1).CreatePaymentCheckoutAsync(default, default, default);
            await CheckoutExtension.ReceivedWithAnyArgs(1).GetCustomerLastCardAsync(default, default, default);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().PayWithSavedCardAsync(default, default, default);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
            _contextExtension.Get("paymentKey").ShouldBeNull();
            _contextExtension.Get("paymentPending").ShouldBeNull();
            _sentMessages.Count.ShouldBe(1);
        }

        [Fact]
        public async Task ErrorShouldGoToTheErrorOutput()
        {
            // Arrange
            SetupCheckout(new Command(EnvelopeId.NewId())
            {
                Status = CommandStatus.Failure,
                Reason = new Reason { Code = 101, Description = "seller_not_found" }
            });

            // Act
            await GetTarget().ProcessInputAsync(Message, BuildFlow(REFERENCE_FILE), CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe("error-output");
            JObject.Parse(_contextExtension.Get("payment"))["errorCode"].Value<string>().ShouldBe("seller_not_found");
            _sentMessages.Count.ShouldBe(0);
        }

        [Fact]
        public async Task FreeTextShouldGoToTheDefaultOutput()
        {
            // Arrange
            _contextExtension.Set(STATE_KEY, PAYMENT_STATE_ID);
            _contextExtension.Set("paymentKey", "6f0c2b1e9a514d8e8f0e3b7a2c9d1e44");
            _contextExtension.Set("payment", "{\"status\":\"sent\",\"awaitInput\":true}");

            // Act
            await GetTarget().ProcessInputAsync(Message, BuildFlow(REFERENCE_FILE), CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe("fallback");
            JObject.Parse(_contextExtension.Get("payment"))["status"].Value<string>().ShouldBe("free_text");
            _contextExtension.Get("paymentKey").ShouldBeNull();
            await CheckoutExtension.DidNotReceiveWithAnyArgs().CreatePaymentCheckoutAsync(default, default, default);
            _sentMessages.Count.ShouldBe(0);
        }

        [Fact]
        public async Task InBlock_AfterSent_StaysInBlock()
        {
            // Arrange
            SetupCheckout(BuildSuccess());

            // Act
            await GetTarget().ProcessInputAsync(Message, BuildFlow(IN_BLOCK_REFERENCE_FILE), CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe(PAYMENT_STATE_ID);
            var output = JObject.Parse(_contextExtension.Get("payment"));
            output["status"].Value<string>().ShouldBe("sent");
            output["awaitInput"].Value<bool>().ShouldBeTrue();
            _contextExtension.Get("paymentKey").ShouldNotBeNull();
            JObject.Parse(_contextExtension.Get("paymentNotice"))["purchaseId"].Value<string>().ShouldBe("0b6e2c8f-91a4-4f3d-8e2b-5c7d9a1e3f60");
            _sentMessages.Count.ShouldBe(1);
        }

        [Fact]
        public async Task InBlock_AfterSent_After24Hours_NextMessageGoesToTheDefaultOutput()
        {
            // Arrange
            SetupCheckout(BuildSuccess());
            SetupDelete();
            var flow = BuildFlow(IN_BLOCK_REFERENCE_FILE);
            await GetTarget().ProcessInputAsync(Message, flow, CancellationToken);
            _contextExtension.Get(STATE_KEY).ShouldBe(PAYMENT_STATE_ID);
            _contextExtension.AdvanceTime(TimeSpan.FromHours(24));

            // Act
            await GetTarget().ProcessInputAsync(TextMessage("ok"), flow, CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe("fallback");
            var output = JObject.Parse(_contextExtension.Get("payment"));
            output["status"].Value<string>().ShouldBe("free_text");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            await CheckoutExtension.ReceivedWithAnyArgs(1).CreatePaymentCheckoutAsync(default, default, default);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
            _contextExtension.Get("paymentKey").ShouldBeNull();
            _contextExtension.Get("paymentNotice").ShouldBeNull();
            _sentMessages.Count.ShouldBe(1);
        }

        [Fact]
        public async Task InBlock_FirstMessage_GoesToSuccessExit()
        {
            // Arrange
            SetupCheckout(BuildSuccess());
            SetupDelete();
            var flow = BuildFlow(IN_BLOCK_REFERENCE_FILE);
            await GetTarget().ProcessInputAsync(Message, flow, CancellationToken);

            // Act
            await GetTarget().ProcessInputAsync(TextMessage("card\u00e1pio"), flow, CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe("success-output");
            var output = JObject.Parse(_contextExtension.Get("payment"));
            output["status"].Value<string>().ShouldBe("sent");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            _contextExtension.Get("paymentKey").ShouldBeNull();
            _contextExtension.Get("paymentNotice").ShouldBeNull();
            await CheckoutExtension.Received(1).DeletePaymentNotificationAsync(PURCHASE_ID, Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>());
            await CheckoutExtension.ReceivedWithAnyArgs(1).CreatePaymentCheckoutAsync(default, default, default);
            _sentMessages.Count.ShouldBe(1);
        }

        [Fact]
        public async Task WaitingShouldStayInTheBlockForTheAnswer()
        {
            // Arrange
            SetupCheckout(BuildSuccess());
            SetupLastCard();

            // Act
            await GetTarget().ProcessInputAsync(Message, BuildFlow(REFERENCE_FILE), CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe(PAYMENT_STATE_ID);
            var output = JObject.Parse(_contextExtension.Get("payment"));
            output["status"].Value<string>().ShouldBe("waiting");
            output["awaitInput"].Value<bool>().ShouldBeTrue();
            _contextExtension.Get("paymentKey").ShouldNotBeNull();
            _contextExtension.Get("paymentPending").ShouldNotBeNull();
            _sentMessages.Count.ShouldBe(1);
        }

        [Fact]
        public async Task Until24h_SavedCard_GoesToTheSuccessOutputWithoutWaiting()
        {
            // Arrange
            SetupCheckout(BuildSuccess());
            SetupLastCard();
            SetupSavedCard();
            var flow = BuildFlow(REFERENCE_FILE);
            await GetTarget().ProcessInputAsync(Message, flow, CancellationToken);

            // Act
            await GetTarget().ProcessInputAsync(ButtonMessage(PAY_BUTTON), flow, CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe("success-output");
            var output = JObject.Parse(_contextExtension.Get("payment"));
            output["status"].Value<string>().ShouldBe("card_payment_requested");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            _contextExtension.Get("paymentKey").ShouldBeNull();
            _contextExtension.Get("paymentPending").ShouldBeNull();
            _contextExtension.Get("paymentNotice").ShouldBeNull();
            await CheckoutExtension.ReceivedWithAnyArgs(1).PayWithSavedCardAsync(default, default, default);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
            _sentMessages.Count.ShouldBe(1);
        }

        [Fact]
        public async Task InBlock_SavedCard_ReturnsToTheBlockAndWaits()
        {
            // Arrange
            var flow = await EnterInBlockWithSavedCardOfferAsync();
            var paymentKey = _contextExtension.Get("paymentKey");

            // Act
            await GetTarget().ProcessInputAsync(ButtonMessage(PAY_BUTTON), flow, CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe(PAYMENT_STATE_ID);
            var output = JObject.Parse(_contextExtension.Get("payment"));
            output["status"].Value<string>().ShouldBe("card_payment_requested");
            output["awaitInput"].Value<bool>().ShouldBeTrue();
            _contextExtension.Get("paymentKey").ShouldBe(paymentKey);
            _contextExtension.GetExpiration("paymentKey").ShouldBe(TimeSpan.FromHours(24));
            JObject.Parse(_contextExtension.Get("paymentNotice"))["purchaseId"].Value<string>().ShouldBe(PURCHASE_ID);
            _contextExtension.GetExpiration("paymentNotice").ShouldBe(TimeSpan.FromHours(24));
            await CheckoutExtension.ReceivedWithAnyArgs(1).CreatePaymentCheckoutAsync(default, default, default);
            await CheckoutExtension.ReceivedWithAnyArgs(1).GetCustomerLastCardAsync(default, default, default);
            await CheckoutExtension.ReceivedWithAnyArgs(1).PayWithSavedCardAsync(default, default, default);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
            _sentMessages.Count.ShouldBe(1);
        }

        [Fact]
        public async Task InBlock_SavedCard_NextMessageSendsDeleteAndGoesToTheSuccessOutput()
        {
            // Arrange
            var flow = await EnterInBlockWithSavedCardOfferAsync();
            await GetTarget().ProcessInputAsync(ButtonMessage(PAY_BUTTON), flow, CancellationToken);

            // Act
            await GetTarget().ProcessInputAsync(TextMessage("ok"), flow, CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe("success-output");
            var output = JObject.Parse(_contextExtension.Get("payment"));
            output["status"].Value<string>().ShouldBe("card_payment_requested");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            await CheckoutExtension.Received(1).DeletePaymentNotificationAsync(PURCHASE_ID, Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>());
            await CheckoutExtension.ReceivedWithAnyArgs(1).CreatePaymentCheckoutAsync(default, default, default);
            await CheckoutExtension.ReceivedWithAnyArgs(1).PayWithSavedCardAsync(default, default, default);
            _contextExtension.Get("paymentKey").ShouldBeNull();
            _contextExtension.Get("paymentNotice").ShouldBeNull();
            _contextExtension.Get("paymentPending").ShouldBeNull();
            _sentMessages.Count.ShouldBe(1);
        }

        [Fact]
        public async Task InBlock_AccessPaymentLink_ReturnsToTheBlockAndWaits()
        {
            // Arrange
            var requests = CaptureCheckoutRequests();
            var flow = await EnterInBlockWithSavedCardOfferAsync();

            // Act
            await GetTarget().ProcessInputAsync(ButtonMessage(ACCESS_PAYMENT_LINK_BUTTON), flow, CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe(PAYMENT_STATE_ID);
            var output = JObject.Parse(_contextExtension.Get("payment"));
            output["status"].Value<string>().ShouldBe("sent");
            output["awaitInput"].Value<bool>().ShouldBeTrue();
            requests.Count.ShouldBe(2);
            requests[1].IdempotencyKey.ShouldBe(requests[0].IdempotencyKey);
            _contextExtension.Get("paymentKey").ShouldBe(requests[0].IdempotencyKey);
            JObject.Parse(_contextExtension.Get("paymentNotice"))["purchaseId"].Value<string>().ShouldBe(PURCHASE_ID);
            await CheckoutExtension.ReceivedWithAnyArgs(1).GetCustomerLastCardAsync(default, default, default);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().PayWithSavedCardAsync(default, default, default);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
            _sentMessages.Count.ShouldBe(2);
        }

        [Fact]
        public async Task InBlock_AccessPaymentLink_NextMessageSendsDeleteAndGoesToTheSuccessOutput()
        {
            // Arrange
            var flow = await EnterInBlockWithSavedCardOfferAsync();
            await GetTarget().ProcessInputAsync(ButtonMessage(ACCESS_PAYMENT_LINK_BUTTON), flow, CancellationToken);

            // Act
            await GetTarget().ProcessInputAsync(TextMessage("ok"), flow, CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe("success-output");
            var output = JObject.Parse(_contextExtension.Get("payment"));
            output["status"].Value<string>().ShouldBe("sent");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            await CheckoutExtension.Received(1).DeletePaymentNotificationAsync(PURCHASE_ID, Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>());
            await CheckoutExtension.ReceivedWithAnyArgs(2).CreatePaymentCheckoutAsync(default, default, default);
            _contextExtension.Get("paymentKey").ShouldBeNull();
            _contextExtension.Get("paymentNotice").ShouldBeNull();
            _sentMessages.Count.ShouldBe(2);
        }

        [Fact]
        public async Task FreeTextAfterTheOfferShouldGoToTheDefaultOutput()
        {
            // Arrange
            SetupCheckout(BuildSuccess());
            SetupLastCard();
            var flow = BuildFlow(REFERENCE_FILE);
            await GetTarget().ProcessInputAsync(Message, flow, CancellationToken);

            // Act
            await GetTarget().ProcessInputAsync(TextMessage("Cart\u00e3o final 1234"), flow, CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe("fallback");
            JObject.Parse(_contextExtension.Get("payment"))["status"].Value<string>().ShouldBe("free_text");
            await CheckoutExtension.DidNotReceiveWithAnyArgs().PayWithSavedCardAsync(default, default, default);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
            _contextExtension.Get("paymentPending").ShouldBeNull();
        }

        [Fact]
        public async Task InBlock_FreeTextOnOffer_GoesToDefaultExit()
        {
            // Arrange
            SetupCheckout(BuildSuccess());
            SetupLastCard();
            SetupDelete();
            var flow = BuildFlow(IN_BLOCK_REFERENCE_FILE);
            await GetTarget().ProcessInputAsync(Message, flow, CancellationToken);

            // Act
            await GetTarget().ProcessInputAsync(TextMessage("quero falar com atendente"), flow, CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe("fallback");
            JObject.Parse(_contextExtension.Get("payment"))["status"].Value<string>().ShouldBe("free_text");
            await CheckoutExtension.Received(1).DeletePaymentNotificationAsync(PURCHASE_ID, Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>());
            _contextExtension.Get("paymentKey").ShouldBeNull();
            _contextExtension.Get("paymentPending").ShouldBeNull();
        }

        private async Task<string> RunNoWaitEntryAsync(JObject block, bool success)
        {
            _contextExtension.Clear();
            _sentMessages.Clear();
            CheckoutExtension.ClearReceivedCalls();
            SetupCheckout(success
                ? BuildSuccess()
                : new Command(EnvelopeId.NewId())
                {
                    Status = CommandStatus.Failure,
                    Reason = new Reason { Code = 101, Description = "seller_not_found" }
                });

            await GetTarget().ProcessInputAsync(Message, BuildFlow(block), CancellationToken);

            var calls = CheckoutExtension.ReceivedCalls().Select(call => call.GetMethodInfo().Name);
            return string.Join(
                "|",
                _contextExtension.Get(STATE_KEY),
                _contextExtension.Get("payment"),
                _contextExtension.Get("paymentKey") ?? "no-key",
                _contextExtension.Get("paymentNotice") ?? "no-notice",
                _sentMessages.Count.ToString(),
                string.Join(",", calls));
        }

        private static JObject ToPreviousBlockShape(JObject block)
        {
            var previous = (JObject)block.DeepClone();
            ((JArray)previous["outputs"]).RemoveAt(0);
            previous.SelectToken("outputActions[0]")["conditions"] = new JArray(
                new JObject { ["source"] = "context", ["variable"] = "paymentKey", ["comparison"] = "exists" });
            return previous;
        }

        private async Task<Flow> EnterInBlockWithSavedCardOfferAsync()
        {
            SetupCheckout(BuildSuccess());
            SetupLastCard();
            SetupSavedCard();
            SetupDelete();
            var flow = BuildFlow(IN_BLOCK_REFERENCE_FILE);
            await GetTarget().ProcessInputAsync(Message, flow, CancellationToken);
            _contextExtension.Get(STATE_KEY).ShouldBe(PAYMENT_STATE_ID);
            JObject.Parse(_contextExtension.Get("payment"))["status"].Value<string>().ShouldBe("waiting");
            return flow;
        }

        private List<PaymentCheckoutRequest> CaptureCheckoutRequests()
        {
            var requests = new List<PaymentCheckoutRequest>();
            CheckoutExtension
                .When(e => e.CreatePaymentCheckoutAsync(Arg.Any<PaymentCheckoutRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>()))
                .Do(ci => requests.Add(ci.ArgAt<PaymentCheckoutRequest>(0)));
            return requests;
        }

        private void SetupLastCard()
        {
            CheckoutExtension
                .GetCustomerLastCardAsync(Arg.Any<CustomerLastCardRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns(new Command(EnvelopeId.NewId())
                {
                    Status = CommandStatus.Success,
                    Resource = new CustomerLastCardResult { ContractVersion = 1, HasCard = true, Id = CARD_ID, LastFourDigits = "1234" }
                });
        }

        private void SetupSavedCard()
        {
            CheckoutExtension
                .PayWithSavedCardAsync(Arg.Any<SavedCardPaymentRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns(new Command(EnvelopeId.NewId())
                {
                    Status = CommandStatus.Success,
                    Resource = new SavedCardPaymentResult { ContractVersion = 1, PurchaseId = PURCHASE_ID, Status = SavedCardPaymentResult.STATUS_PROCESSING }
                });
        }

        private void SetupDelete()
        {
            CheckoutExtension
                .DeletePaymentNotificationAsync(Arg.Any<string>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns(new Command(EnvelopeId.NewId()) { Status = CommandStatus.Success });
        }

        private Message TextMessage(string text)
        {
            return new Message
            {
                Id = EnvelopeId.NewId(),
                From = Message.From,
                To = Message.To,
                Content = new PlainText { Text = text },
                Metadata = new Dictionary<string, string>()
            };
        }

        private Message ButtonMessage(string buttonId)
        {
            var message = TextMessage("Cart\u00e3o final 1234");
            message.Metadata["#wa.interactive.button_reply.id"] = buttonId;
            return message;
        }

        [Fact]
        public async Task ItemsVariableShouldBeReplacedByTheBuilderAndReadInReais()
        {
            // Arrange
            SetupCheckout(BuildSuccess());
            PaymentCheckoutRequest request = null;
            CheckoutExtension
                .When(e => e.CreatePaymentCheckoutAsync(Arg.Any<PaymentCheckoutRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>()))
                .Do(ci => request = ci.ArgAt<PaymentCheckoutRequest>(0));
            _contextExtension.Set(
                "orderItems",
                "[{\"retailer_id\":\"sku-1\",\"name\":\"Camiseta \\\"azul\\\"\",\"amount\":{\"value\":49.9,\"offset\":100},\"quantity\":2}]");
            var block = FixtureLoader.ReadObject(REFERENCE_FILE);
            block.SelectToken("inputActions[0].settings")["products"] = "{{orderItems}}";

            // Act
            await GetTarget().ProcessInputAsync(Message, BuildFlow(block), CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe("success-output");
            JObject.Parse(_contextExtension.Get("payment"))["status"].Value<string>().ShouldBe("sent");
            request.Items.Length.ShouldBe(1);
            request.Items[0].Description.ShouldBe("Camiseta \"azul\"");
            request.Items[0].Quantity.ShouldBe(2);
            request.Items[0].Amount.ShouldBe(4990L);
            _sentMessages.Count.ShouldBe(1);
            var parameters = JObject.Parse(JsonConvert.SerializeObject(_sentMessages[0].Content)).SelectToken("interactive.action.parameters");
            parameters.SelectToken("total_amount.value").Value<long>().ShouldBe(9980L);
            parameters.SelectToken("order.items[0].retailer_id").Value<string>().ShouldBe("sku-1");
        }

        private void SetupCheckout(Command response)
        {
            CheckoutExtension
                .CreatePaymentCheckoutAsync(Arg.Any<PaymentCheckoutRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns(response);
        }

        private static Command BuildSuccess()
        {
            return new Command(EnvelopeId.NewId())
            {
                Status = CommandStatus.Success,
                Resource = FixtureLoader.ReadObject("PaymentCheckoutResult.full.json").ToObject<PaymentCheckoutResult>()
            };
        }

        private static Flow BuildFlow(string referenceFile)
        {
            return BuildFlow(FixtureLoader.ReadObject(referenceFile));
        }

        private static Flow BuildFlow(JObject block)
        {
            var paymentState = block.ToObject<State>();
            return new Flow
            {
                Id = FLOW_ID,
                States = new[]
                {
                    new State
                    {
                        Id = "start",
                        Root = true,
                        Input = new Input(),
                        Outputs = new[] { new Output { StateId = PAYMENT_STATE_ID } }
                    },
                    paymentState,
                    WaitingState("error-output"),
                    WaitingState("success-output"),
                    WaitingState("fallback")
                }
            };
        }

        private static State WaitingState(string id) => new State { Id = id, Input = new Input() };

        private sealed class InMemoryContextExtension : IContextExtension
        {
            private readonly ConcurrentDictionary<string, Document> _variables =
                new ConcurrentDictionary<string, Document>(StringComparer.OrdinalIgnoreCase);
            private readonly ConcurrentDictionary<string, TimeSpan> _expirations =
                new ConcurrentDictionary<string, TimeSpan>(StringComparer.OrdinalIgnoreCase);
            private readonly ConcurrentDictionary<string, TimeSpan> _expiresAt =
                new ConcurrentDictionary<string, TimeSpan>(StringComparer.OrdinalIgnoreCase);
            private TimeSpan _now;

            public string Get(string name) => _variables.TryGetValue(name, out var document) ? (document as PlainText)?.Text : null;

            public TimeSpan? GetExpiration(string name) => _expirations.TryGetValue(name, out var expiration) ? expiration : (TimeSpan?)null;

            public void Set(string name, string value) => Store(name, new PlainText { Text = value }, default);

            public void Clear()
            {
                _variables.Clear();
                _expirations.Clear();
                _expiresAt.Clear();
            }

            public void AdvanceTime(TimeSpan elapsed)
            {
                _now += elapsed;
                foreach (var entry in _expiresAt)
                {
                    if (entry.Value <= _now)
                    {
                        Remove(entry.Key);
                    }
                }
            }

            private void Store(string name, Document document, TimeSpan expiration)
            {
                _variables[name] = document;
                if (expiration == default)
                {
                    _expirations.TryRemove(name, out _);
                    _expiresAt.TryRemove(name, out _);
                    return;
                }

                _expirations[name] = expiration;
                _expiresAt[name] = _now + expiration;
            }

            private void Remove(string name)
            {
                _variables.TryRemove(name, out _);
                _expirations.TryRemove(name, out _);
                _expiresAt.TryRemove(name, out _);
            }

            public Task<T> GetVariableAsync<T>(Identity identity, string variableName, CancellationToken cancellationToken)
                where T : Document
                => Task.FromResult(_variables.TryGetValue(variableName, out var document) ? document as T : null);

            public Task SetVariableAsync<T>(Identity identity, string variableName, T document, CancellationToken cancellationToken, TimeSpan expiration = default)
                where T : Document
            {
                Store(variableName, document, expiration);
                return Task.CompletedTask;
            }

            public Task SetGlobalVariableAsync<T>(string variableName, T document, CancellationToken cancellationToken, TimeSpan expiration = default)
                where T : Document
            {
                Store(variableName, document, expiration);
                return Task.CompletedTask;
            }

            public Task DeleteVariableAsync(Identity identity, string variableName, CancellationToken cancellationToken)
            {
                Remove(variableName);
                return Task.CompletedTask;
            }

            public Task DeleteGlobalVariableAsync(string variableName, CancellationToken cancellationToken)
            {
                Remove(variableName);
                return Task.CompletedTask;
            }

            public Task<DocumentCollection> GetVariablesAsync(Identity identity, int skip = 0, int take = 100, CancellationToken cancellationToken = default)
                => Task.FromResult(new DocumentCollection { ItemType = PlainText.MediaType, Total = 0, Items = new Document[0] });
        }
    }
}
