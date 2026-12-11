using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lime.Protocol;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Shouldly;
using Take.Blip.Builder.Actions.Checkout;
using Take.Blip.Builder.Actions.Checkout.Settings;
using Takenet.Iris.Messaging.Payment;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentsActionSavedCardOfferTests : PaymentsActionTestsBase
    {
        private static CheckoutSettings BuildOfferSettings(PaymentMethodSettings[] methods = null, JToken notificationScope = null, JToken products = null)
        {
            var settings = BuildSettings(methods: methods ?? LinkAndPixMethods(), notificationScope: notificationScope, products: products);
            settings.SavedCardOffer = true;
            return settings;
        }

        [Fact]
        public async Task OfferWithSavedCardShouldSendTheButtonsAndWaitForTheAnswer()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            SetupLastCard();

            // Act
            await GetTarget().ExecuteAsync(Context, BuildOfferSettings(), CancellationToken);

            // Assert
            LastCardRequest.ContractVersion.ShouldBe(1);
            LastCardRequest.PurchaseId.ShouldBe(PurchaseId);
            LastCommandMetadata.ShouldContainKeyAndValue("#envelope.sendToServerRequired", "true");

            SentMessages.Count.ShouldBe(1);
            var offer = SerializeDocument(SentMessages[0].Content);
            offer["type"].Value<string>().ShouldBe("interactive");
            offer.SelectToken("interactive.type").Value<string>().ShouldBe("button");
            var buttons = (JArray)offer.SelectToken("interactive.action.buttons");
            buttons.Count.ShouldBe(2);
            buttons[0].SelectToken("reply.id").Value<string>().ShouldBe("PAY_ONE_CLICK_" + CardId);
            buttons[0].SelectToken("reply.title").Value<string>().ShouldBe("Cartão final 1234");
            buttons[1].SelectToken("reply.id").Value<string>().ShouldBe("ACCESS_PAYMENT_LINK");
            buttons[1].SelectToken("reply.title").Value<string>().ShouldBe("Outra forma");
            offer.ToString().ShouldNotContain("order_details");

            var pending = JObject.Parse(SetVariables["paymentPending"]);
            pending.Properties().Select(p => p.Name).ShouldBe(new[] { "purchaseId", "cardId", "cardLastFourDigits" });
            pending["purchaseId"].Value<string>().ShouldBe(PurchaseId);
            pending["cardId"].Value<string>().ShouldBe(CardId);
            pending["cardLastFourDigits"].Value<string>().ShouldBe("1234");
            SetExpirations["paymentPending"].ShouldBe(TimeSpan.FromMinutes(30));

            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("waiting");
            output["awaitInput"].Value<bool>().ShouldBeTrue();
            output["checkoutId"].Value<string>().ShouldBe(PurchaseId);
            output["errorCode"].Type.ShouldBe(JTokenType.Null);
            DeletedVariables.ShouldNotContain("paymentKey");
            DeletedVariables.ShouldNotContain("paymentPending");
        }

        [Theory]
        [InlineData("until_24h")]
        [InlineData("in_block")]
        public async Task Waiting_PaymentKeyExpiresIn30Minutes(string scope)
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            SetupLastCard();

            // Act
            await GetTarget().ExecuteAsync(Context, BuildOfferSettings(notificationScope: JValue.CreateString(scope)), CancellationToken);

            // Assert
            SetExpirations["paymentKey"].ShouldBe(TimeSpan.FromMinutes(30));
            SetExpirations["paymentPending"].ShouldBe(TimeSpan.FromMinutes(30));
            SetVariables["paymentKey"].ShouldBe(LastRequest.IdempotencyKey);
            SetVariables.ShouldNotContainKey("paymentNotice");
            GetOutput()["status"].Value<string>().ShouldBe("waiting");
        }

        [Fact]
        public async Task OfferBodyShouldSummarizeTheOrderFromCents()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            SetupLastCard();
            var products = JArray.Parse("[{\"description\":\"T-shirt\",\"quantity\":2,\"amount\":4990},{\"description\":\"Sofa\",\"quantity\":1,\"amount\":123456}]");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildOfferSettings(products: products), CancellationToken);

            // Assert
            var body = SerializeDocument(SentMessages[0].Content).SelectToken("interactive.body.text").Value<string>();
            body.ShouldBe(
                "\U0001F6D2 Resumo do seu pedido\n\n" +
                "*T-shirt*\n2 x R$ 49,90 = R$ 99,80\n\n" +
                "*Sofa*\n1 x R$ 1.234,56 = R$ 1.234,56\n\n" +
                "-------------------------------\n" +
                "*Valor total: R$ 1.334,36*\n" +
                "-------------------------------\n\n" +
                "Como deseja pagar?\n\n");
        }

        [Theory]
        [InlineData(0L, "0,00")]
        [InlineData(5L, "0,05")]
        [InlineData(4990L, "49,90")]
        [InlineData(100000L, "1.000,00")]
        [InlineData(123456789L, "1.234.567,89")]
        public void MoneyShouldBeFormattedInReais(long cents, string expected)
        {
            SavedCardOfferFactory.FormatMoney(cents).ShouldBe(expected);
        }

        [Fact]
        public async Task OfferBodyShouldBeTruncatedAtTheWhatsAppLimit()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            SetupLastCard();
            var item = "{\"description\":\"" + new string('a', 200) + "\",\"quantity\":1,\"amount\":100}";
            var products = JArray.Parse("[" + string.Join(",", Enumerable.Repeat(item, 10)) + "]");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildOfferSettings(products: products), CancellationToken);

            // Assert
            SerializeDocument(SentMessages[0].Content).SelectToken("interactive.body.text").Value<string>().Length.ShouldBe(1024);
        }

        public static IEnumerable<object[]> NoOfferResponses()
        {
            yield return new object[] { "hasCard false", Success(new CustomerLastCardResult { HasCard = false, Id = CardId, LastFourDigits = "1234" }) };
            yield return new object[] { "hasCard null", Success(new CustomerLastCardResult { HasCard = null, Id = CardId, LastFourDigits = "1234" }) };
            yield return new object[] { "without id", Success(new CustomerLastCardResult { HasCard = true, Id = " ", LastFourDigits = "1234" }) };
            yield return new object[] { "without digits", Success(new CustomerLastCardResult { HasCard = true, Id = CardId, LastFourDigits = null }) };
            yield return new object[] { "five digits", Success(new CustomerLastCardResult { HasCard = true, Id = CardId, LastFourDigits = "12345" }) };
            yield return new object[] { "not digits", Success(new CustomerLastCardResult { HasCard = true, Id = CardId, LastFourDigits = "12a4" }) };
            yield return new object[] { "unexpected type", Success(new JsonDocument()) };
            yield return new object[] { "no resource", Success(null) };
            yield return new object[] { "failure", new Command(EnvelopeId.NewId()) { Status = CommandStatus.Failure, Reason = new Reason { Code = 101, Description = "checkout_not_found" } } };
            yield return new object[] { "null response", null };
        }

        [Theory]
        [MemberData(nameof(NoOfferResponses))]
        public async Task NoUsableCardShouldSendTheOrderWithoutOffer(string scenario, Command response)
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            SetupLastCardResponse(response);

            // Act
            await GetTarget().ExecuteAsync(Context, BuildOfferSettings(), CancellationToken);

            // Assert
            await CheckoutExtension.ReceivedWithAnyArgs(1).GetCustomerLastCardAsync(default, default, default);
            AssertOrderSentWithoutOffer(scenario);
        }

        [Fact]
        public async Task LastCardTransportErrorShouldSendTheOrderWithoutOffer()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            SetupLastCardException(new InvalidOperationException("transport"));

            // Act
            var exception = await Record.ExceptionAsync(() => GetTarget().ExecuteAsync(Context, BuildOfferSettings(), CancellationToken));

            // Assert
            exception.ShouldBeNull();
            AssertOrderSentWithoutOffer("transport error");
        }

        [Fact]
        public async Task LastCardTimeoutShouldSendTheOrderWithoutOffer()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            CheckoutExtension.GetCustomerLastCardAsync(
                    Arg.Any<CustomerLastCardRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns(async ci =>
                {
                    await Task.Delay(Timeout.Infinite, ci.ArgAt<CancellationToken>(2));
                    return (Command)null;
                });

            // Act
            await GetTarget(TimeSpan.FromMilliseconds(50)).ExecuteAsync(Context, BuildOfferSettings(), CancellationToken);

            // Assert
            AssertOrderSentWithoutOffer("timeout");
        }

        [Fact]
        public async Task OfferDisabledShouldNotAskForTheLastCard()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            var settings = BuildOfferSettings();
            settings.SavedCardOffer = false;

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            await CheckoutExtension.DidNotReceiveWithAnyArgs().GetCustomerLastCardAsync(default, default, default);
            AssertOrderSentWithoutOffer("offer disabled");
        }

        [Fact]
        public async Task OfferWithoutPaymentLinkMethodShouldNotAskForTheLastCard()
        {
            // Arrange
            SetupCheckoutResult(BuildResult(withLink: false));

            // Act
            await GetTarget().ExecuteAsync(Context, BuildOfferSettings(PixOnlyMethod()), CancellationToken);

            // Assert
            await CheckoutExtension.DidNotReceiveWithAnyArgs().GetCustomerLastCardAsync(default, default, default);
            AssertOrderSentWithoutOffer("pix only");
        }

        [Fact]
        public async Task OfferOutsideWhatsAppShouldNotAskForTheLastCard()
        {
            // Arrange
            SetContactDomain("messenger.gw.msging.net");
            SetupCheckoutResult(BuildResult(withPix: false));

            // Act
            await GetTarget().ExecuteAsync(Context, BuildOfferSettings(LinkOnlyMethod()), CancellationToken);

            // Assert
            await CheckoutExtension.DidNotReceiveWithAnyArgs().GetCustomerLastCardAsync(default, default, default);
            SentMessages.Count.ShouldBe(1);
            SentMessages[0].Content.ShouldBeOfType<Lime.Messaging.Contents.WebLink>();
            GetOutput()["status"].Value<string>().ShouldBe("sent");
        }

        [Fact]
        public async Task OfferWithTheOwnProviderShouldBeIgnored()
        {
            // Arrange
            var settings = BuildOwnSettings(new[] { OwnLink() });
            settings.SavedCardOffer = true;

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            await AssertNoPaymentCommandSentAsync();
            GetOutput()["status"].Value<string>().ShouldBe("sent");
        }

        [Fact]
        public async Task CheckoutFailureShouldNotAskForTheLastCard()
        {
            // Arrange
            SetupCheckoutResult(null, CommandStatus.Failure, new Reason { Code = 101, Description = "seller_not_found" });

            // Act
            await GetTarget().ExecuteAsync(Context, BuildOfferSettings(), CancellationToken);

            // Assert
            await CheckoutExtension.DidNotReceiveWithAnyArgs().GetCustomerLastCardAsync(default, default, default);
            GetOutput()["errorCode"].Value<string>().ShouldBe("seller_not_found");
        }

        [Fact]
        public async Task OfferDeliveryFailureShouldBecomeErrorWithoutException()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            SetupLastCard();
            Sender.SendMessageAsync(Arg.Any<Message>(), Arg.Any<CancellationToken>()).Returns<Task>(_ => throw new InvalidOperationException("send"));

            // Act
            var exception = await Record.ExceptionAsync(() => GetTarget().ExecuteAsync(Context, BuildOfferSettings(), CancellationToken));

            // Assert
            exception.ShouldBeNull();
            GetOutput()["status"].Value<string>().ShouldBe("error");
            DeletedVariables.ShouldContain("paymentPending");
            DeletedVariables.ShouldContain("paymentKey");
        }

        [Fact]
        public async Task LastCardCommandShouldUseTheCommandTimeout()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            var token = default(CancellationToken);
            CheckoutExtension.GetCustomerLastCardAsync(
                    Arg.Any<CustomerLastCardRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    token = ci.ArgAt<CancellationToken>(2);
                    return (Command)null;
                });

            // Act
            await GetTarget().ExecuteAsync(Context, BuildOfferSettings(), CancellationToken);

            // Assert
            token.CanBeCanceled.ShouldBeTrue();
            token.ShouldNotBe(CancellationToken);
        }

        private void AssertOrderSentWithoutOffer(string scenario)
        {
            SentMessages.Count.ShouldBe(1, scenario);
            SerializeDocument(SentMessages[0].Content).SelectToken("interactive.type").Value<string>().ShouldBe("order_details", scenario);
            SetVariables.ShouldNotContainKey("paymentPending", scenario);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("sent", scenario);
            output["awaitInput"].Value<bool>().ShouldBeFalse(scenario);
            DeletedVariables.ShouldContain("paymentKey", scenario);
        }

        private static Command Success(Document resource)
        {
            return new Command(EnvelopeId.NewId()) { Status = CommandStatus.Success, Resource = resource };
        }
    }
}
