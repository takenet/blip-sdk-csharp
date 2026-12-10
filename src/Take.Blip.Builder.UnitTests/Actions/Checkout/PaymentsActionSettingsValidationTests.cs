using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Shouldly;
using Take.Blip.Builder.Actions.Checkout.Settings;
using Takenet.Iris.Messaging.Payment;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentsActionSettingsValidationTests : PaymentsActionTestsBase
    {
        private async Task AssertInvalidSettingsAsync(CheckoutSettings settings)
        {
            SetupCheckoutResult(BuildResult());

            var exception = await Record.ExceptionAsync(() => GetTarget().ExecuteAsync(Context, settings, CancellationToken));

            exception.ShouldBeNull();
            await CheckoutExtension.DidNotReceive().CreatePaymentCheckoutAsync(
                Arg.Any<PaymentCheckoutRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>());
            SentMessages.Count.ShouldBe(0);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("error");
            output["errorCode"].Value<string>().ShouldBe("invalid_settings");
        }

        [Fact]
        public async Task UnknownProviderShouldBeInvalidSettings()
        {
            var settings = BuildSettings();
            settings.Provider = "paypal";
            await AssertInvalidSettingsAsync(settings);
        }

        [Fact]
        public async Task OwnProviderShouldBeInvalidSettingsBeforePay32()
        {
            await AssertInvalidSettingsAsync(BuildSettings(provider: CheckoutSettings.PROVIDER_OWN));
        }

        [Fact]
        public async Task MissingMerchantShouldBeInvalidSettings()
        {
            var settings = BuildSettings();
            settings.Merchant = string.Empty;
            await AssertInvalidSettingsAsync(settings);
        }

        [Fact]
        public async Task NonBrlCurrencyShouldBeInvalidSettings()
        {
            var settings = BuildSettings();
            settings.Currency = "USD";
            await AssertInvalidSettingsAsync(settings);
        }

        [Fact]
        public async Task MissingMessageShouldBeInvalidSettings()
        {
            await AssertInvalidSettingsAsync(BuildSettings(message: "   "));
        }

        [Fact]
        public async Task ThreeMethodsShouldBeInvalidSettings()
        {
            var methods = new[]
            {
                Method(CheckoutSettings.PAYMENT_METHOD_LINK),
                Method(CheckoutSettings.PAYMENT_METHOD_PIX),
                Method(CheckoutSettings.PAYMENT_METHOD_LINK)
            };
            await AssertInvalidSettingsAsync(BuildSettings(methods: methods));
        }

        [Fact]
        public async Task ZeroMethodsShouldBeInvalidSettings()
        {
            await AssertInvalidSettingsAsync(BuildSettings(methods: new PaymentMethodSettings[0]));
        }

        [Fact]
        public async Task RepeatedMethodShouldBeInvalidSettings()
        {
            var methods = new[] { Method(CheckoutSettings.PAYMENT_METHOD_PIX), Method(CheckoutSettings.PAYMENT_METHOD_PIX) };
            await AssertInvalidSettingsAsync(BuildSettings(methods: methods));
        }

        [Fact]
        public async Task BankSlipMethodShouldBeInvalidSettings()
        {
            await AssertInvalidSettingsAsync(BuildSettings(methods: new[] { Method(CheckoutSettings.PAYMENT_METHOD_BANK_SLIP) }));
        }

        [Fact]
        public async Task CustomMessageWithEmptyTextShouldBeInvalidSettings()
        {
            var methods = new[]
            {
                new PaymentMethodSettings
                {
                    PaymentMethod = CheckoutSettings.PAYMENT_METHOD_LINK,
                    StatusMessages = new PaymentStatusMessagesSettings { Mode = PaymentStatusMessages.MODE_CUSTOM, Approved = "ok", Denied = "   " }
                }
            };
            await AssertInvalidSettingsAsync(BuildSettings(methods: methods));
        }

        [Fact]
        public async Task EmptyProductsShouldBeInvalidSettings()
        {
            await AssertInvalidSettingsAsync(BuildSettings(products: JArray.Parse("[]")));
        }

        [Fact]
        public async Task ContractItemWithDecimalAmountShouldBeInvalidSettings()
        {
            await AssertInvalidSettingsAsync(BuildSettings(products: JArray.Parse("[{\"description\":\"T-shirt\",\"quantity\":1,\"amount\":49.9}]")));
        }

        [Fact]
        public async Task ContractItemWithoutDescriptionShouldBeInvalidSettings()
        {
            await AssertInvalidSettingsAsync(BuildSettings(products: JArray.Parse("[{\"quantity\":1,\"amount\":4990}]")));
        }

        [Fact]
        public async Task ContractItemWithZeroQuantityShouldBeInvalidSettings()
        {
            await AssertInvalidSettingsAsync(BuildSettings(products: JArray.Parse("[{\"description\":\"T-shirt\",\"quantity\":0,\"amount\":4990}]")));
        }

        [Theory]
        [InlineData("\"IN_BLOCK\"")]
        [InlineData("\"always\"")]
        [InlineData("\"\"")]
        [InlineData("1")]
        [InlineData("true")]
        [InlineData("{}")]
        [InlineData("[]")]
        public async Task UnknownNotificationScopeShouldBeInvalidSettings(string scopeJson)
        {
            await AssertInvalidSettingsAsync(BuildSettings(notificationScope: JToken.Parse(scopeJson)));
        }

        [Theory]
        [InlineData("\"until_24h\"")]
        [InlineData("\"in_block\"")]
        [InlineData("null")]
        public async Task KnownOrNullNotificationScopeShouldBeAccepted(string scopeJson)
        {
            // Arrange
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(notificationScope: JToken.Parse(scopeJson)), CancellationToken);

            // Assert
            GetOutput()["status"].Value<string>().ShouldBe("sent");
        }

        [Theory]
        [InlineData("goods")]
        [InlineData("physical")]
        [InlineData("DIGITAL-GOODS")]
        [InlineData("digital-goods ")]
        public async Task UnknownTypeShouldBeInvalidSettings(string type)
        {
            var settings = BuildSettings();
            settings.Type = type;
            await AssertInvalidSettingsAsync(settings);
        }

        [Theory]
        [InlineData("digital-goods", "digital-goods", "digital")]
        [InlineData("physical-goods", "physical-goods", "physical")]
        [InlineData(null, "digital-goods", "digital")]
        [InlineData("", "digital-goods", "digital")]
        public async Task KnownOrMissingTypeShouldBeAccepted(string type, string orderType, string productType)
        {
            // Arrange
            var settings = BuildSettings();
            settings.Type = type;
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            GetOutput()["status"].Value<string>().ShouldBe("sent");
            LastRequest.ProductType.ShouldBe(productType);
            var order = JObject.Parse(JsonConvert.SerializeObject(SentMessages[0].Content));
            order.SelectToken("interactive.action.parameters.type").Value<string>().ShouldBe(orderType);
        }

        [Fact]
        public async Task OwnProviderShouldBeInvalidSettingsWhateverTheNotificationScope()
        {
            await AssertInvalidSettingsAsync(BuildSettings(provider: CheckoutSettings.PROVIDER_OWN, notificationScope: JValue.CreateString("anything")));
        }

        [Fact]
        public async Task MethodProviderDifferentFromBlockShouldBeInvalidSettings()
        {
            var methods = LinkAndPixMethods();
            methods[1].Provider = CheckoutSettings.PROVIDER_OWN;
            await AssertInvalidSettingsAsync(BuildSettings(methods: methods));
        }

        [Fact]
        public async Task MethodProviderEqualToBlockShouldBeAccepted()
        {
            // Arrange
            var methods = LinkAndPixMethods();
            methods[0].Provider = CheckoutSettings.PROVIDER_CHECKOUT;
            methods[1].Provider = CheckoutSettings.PROVIDER_CHECKOUT;
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(methods: methods), CancellationToken);

            // Assert
            GetOutput()["status"].Value<string>().ShouldBe("sent");
        }

        [Fact]
        public async Task MissingStatusMessagesShouldBeInvalidSettings()
        {
            var methods = LinkOnlyMethod();
            methods[0].StatusMessages = null;
            await AssertInvalidSettingsAsync(BuildSettings(methods: methods));
        }

        [Fact]
        public async Task UnknownStatusMessagesModeShouldBeInvalidSettings()
        {
            var methods = LinkOnlyMethod();
            methods[0].StatusMessages.Mode = "silent";
            await AssertInvalidSettingsAsync(BuildSettings(methods: methods));
        }

        [Theory]
        [InlineData(null, "denied")]
        [InlineData("ok", "")]
        public async Task CustomLinkMessagesWithEmptyTextShouldBeInvalidSettings(string approved, string denied)
        {
            var methods = LinkOnlyMethod();
            methods[0].StatusMessages = new PaymentStatusMessagesSettings { Mode = PaymentStatusMessages.MODE_CUSTOM, Approved = approved, Denied = denied };
            await AssertInvalidSettingsAsync(BuildSettings(methods: methods));
        }

        [Fact]
        public async Task CustomPixMessagesWithEmptyExpiredShouldBeInvalidSettings()
        {
            var methods = PixOnlyMethod();
            methods[0].StatusMessages.Expired = " ";
            await AssertInvalidSettingsAsync(BuildSettings(methods: methods));
        }

        [Fact]
        public async Task NullMethodsShouldBeInvalidSettings()
        {
            var settings = BuildSettings();
            settings.PaymentMethods = null;
            await AssertInvalidSettingsAsync(settings);
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("{\"name\":\"T-shirt\"}")]
        [InlineData("")]
        public async Task ProductsTextThatIsNotAJsonArrayShouldBeInvalidSettings(string text)
        {
            await AssertInvalidSettingsAsync(BuildSettings(products: JValue.CreateString(text)));
        }

        [Fact]
        public async Task ContractItemWithTextAmountShouldBeInvalidSettings()
        {
            await AssertInvalidSettingsAsync(BuildSettings(products: JArray.Parse("[{\"description\":\"T-shirt\",\"quantity\":1,\"amount\":\"4990\"}]")));
        }

        [Theory]
        [InlineData("[{\"retailer_id\":\"1\",\"amount\":{\"value\":49.9},\"quantity\":1}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":49.9},\"quantity\":-1}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":49.9},\"quantity\":1.5}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":49.9},\"quantity\":\"-1\"}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":49.9},\"quantity\":\"1.5\"}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":49.9},\"quantity\":\"abc\"}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":\"abc\"}}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":0.004}}]")]
        public async Task InvalidLegacyItemInVariableShouldBeInvalidSettings(string itemsJson)
        {
            await AssertInvalidSettingsAsync(BuildSettings(products: JValue.CreateString(itemsJson)));
        }

        [Theory]
        [InlineData("{\"offset\":100}")]
        [InlineData("{\"value\":0,\"offset\":100}")]
        [InlineData("{\"value\":-10,\"offset\":100}")]
        [InlineData("{\"value\":\"49,9\",\"offset\":100}")]
        [InlineData("{\"value\":null,\"offset\":100}")]
        public async Task LegacyItemWithoutAValidValueShouldSendNoCommandAndNoMessage(string amountJson)
        {
            // Arrange
            var products = JValue.CreateString($"[{{\"retailer_id\":\"1\",\"name\":\"Camiseta\",\"amount\":{amountJson},\"quantity\":1}}]");

            // Act + Assert
            await AssertInvalidSettingsAsync(BuildSettings(products: products));
            await Sender.DidNotReceive().SendMessageAsync(Arg.Any<Lime.Protocol.Message>(), Arg.Any<CancellationToken>());
        }

        [Theory]
        [InlineData("[{\"name\":{\"text\":\"T-shirt\"},\"amount\":{\"value\":49.9},\"quantity\":1}]")]
        [InlineData("[{\"retailer_id\":{\"id\":\"1\"},\"name\":\"T-shirt\",\"amount\":{\"value\":49.9}}]")]
        [InlineData("[{\"description\":{\"text\":\"T-shirt\"},\"quantity\":1,\"amount\":4990}]")]
        [InlineData("[{\"description\":[\"T-shirt\"],\"quantity\":1,\"amount\":4990}]")]
        public async Task ItemTextFieldWithObjectOrArrayShouldBeInvalidSettings(string itemsJson)
        {
            await AssertInvalidSettingsAsync(BuildSettings(products: JValue.CreateString(itemsJson)));
        }

        [Fact]
        public async Task SettingsFromJsonWithWrongTypesShouldBeInvalidSettingsWithoutException()
        {
            // Arrange
            var json = FixtureLoader.ReadObject("payment-settings-v0.2.without-notification-scope.json");
            json["products"] = 42;
            json["notificationScope"] = new JObject();
            SetupCheckoutResult(BuildResult());

            // Act
            var exception = await Record.ExceptionAsync(() => GetTarget().ExecuteAsync(Context, json, CancellationToken));

            // Assert
            exception.ShouldBeNull();
            await AssertNoCommandSentAsync();
            SentMessages.Count.ShouldBe(0);
            GetOutput()["errorCode"].Value<string>().ShouldBe("invalid_settings");
        }

        private static PaymentMethodSettings Method(string method)
        {
            return new PaymentMethodSettings
            {
                PaymentMethod = method,
                StatusMessages = new PaymentStatusMessagesSettings
                {
                    Mode = PaymentStatusMessages.MODE_CUSTOM,
                    Approved = "ok",
                    Denied = "denied",
                    Expired = "expired"
                }
            };
        }
    }
}
