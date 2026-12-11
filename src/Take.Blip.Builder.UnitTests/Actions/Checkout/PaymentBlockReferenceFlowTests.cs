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
            JObject.Parse(_contextExtension.Get("payment"))["status"].Value<string>().ShouldBe("sent");
            _contextExtension.Get("paymentKey").ShouldBeNull();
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
        public async Task InBlock_NextMessageShouldGoToTheDefaultOutput()
        {
            // Arrange
            SetupCheckout(BuildSuccess());
            var flow = BuildFlow(IN_BLOCK_REFERENCE_FILE);
            await GetTarget().ProcessInputAsync(Message, flow, CancellationToken);

            // Act
            await GetTarget().ProcessInputAsync(Message, flow, CancellationToken);

            // Assert
            _contextExtension.Get(STATE_KEY).ShouldBe("fallback");
            JObject.Parse(_contextExtension.Get("payment"))["status"].Value<string>().ShouldBe("free_text");
            _contextExtension.Get("paymentKey").ShouldBeNull();
            _contextExtension.Get("paymentNotice").ShouldBeNull();
            await CheckoutExtension.ReceivedWithAnyArgs(1).CreatePaymentCheckoutAsync(default, default, default);
            _sentMessages.Count.ShouldBe(1);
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

            public string Get(string name) => _variables.TryGetValue(name, out var document) ? (document as PlainText)?.Text : null;

            public void Set(string name, string value) => _variables[name] = new PlainText { Text = value };

            public Task<T> GetVariableAsync<T>(Identity identity, string variableName, CancellationToken cancellationToken)
                where T : Document
                => Task.FromResult(_variables.TryGetValue(variableName, out var document) ? document as T : null);

            public Task SetVariableAsync<T>(Identity identity, string variableName, T document, CancellationToken cancellationToken, TimeSpan expiration = default)
                where T : Document
            {
                _variables[variableName] = document;
                return Task.CompletedTask;
            }

            public Task SetGlobalVariableAsync<T>(string variableName, T document, CancellationToken cancellationToken, TimeSpan expiration = default)
                where T : Document
            {
                _variables[variableName] = document;
                return Task.CompletedTask;
            }

            public Task DeleteVariableAsync(Identity identity, string variableName, CancellationToken cancellationToken)
            {
                _variables.TryRemove(variableName, out _);
                return Task.CompletedTask;
            }

            public Task DeleteGlobalVariableAsync(string variableName, CancellationToken cancellationToken)
            {
                _variables.TryRemove(variableName, out _);
                return Task.CompletedTask;
            }

            public Task<DocumentCollection> GetVariablesAsync(Identity identity, int skip = 0, int take = 100, CancellationToken cancellationToken = default)
                => Task.FromResult(new DocumentCollection { ItemType = PlainText.MediaType, Total = 0, Items = new Document[0] });
        }
    }
}
