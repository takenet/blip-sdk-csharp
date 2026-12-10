using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Shouldly;
using Take.Blip.Builder.Actions.Checkout.Settings;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentsActionOwnProviderValidationTests : PaymentsActionTestsBase
    {
        [Theory]
        [InlineData("javascript:alert(1)")]
        [InlineData("http://loja.example")]
        [InlineData("data:text/html,hello")]
        [InlineData("ftp://loja.example/pay")]
        [InlineData("/relative/pay")]
        [InlineData("loja.example/pay")]
        [InlineData("https://")]
        [InlineData("")]
        [InlineData(null)]
        public async Task LinkThatIsNotAbsoluteHttpsShouldBeInvalidSettings(string link)
        {
            await AssertInvalidAsync(BuildOwnSettings(new[] { OwnLink(link) }));
        }

        [Theory]
        [InlineData("cpf", "1234567890")]
        [InlineData("cpf", "123456789012")]
        [InlineData("cpf", "111.111.111-11")]
        [InlineData("cpf", "00000000000")]
        [InlineData("cnpj", "11111111111111")]
        [InlineData("cnpj", "1234567800019")]
        [InlineData("cnpj", "12.345.678/0001-9")]
        [InlineData("email", "loja@")]
        [InlineData("email", "loja.example")]
        [InlineData("email", "loja @example.com")]
        [InlineData("email", "loja@example")]
        [InlineData("phone", "")]
        [InlineData("phone", "   ")]
        [InlineData("random", "")]
        [InlineData("random", null)]
        [InlineData("cpf", null)]
        public async Task PixKeyInvalidForItsTypeShouldBeInvalidSettings(string keyType, string key)
        {
            await AssertInvalidAsync(BuildOwnSettings(new[] { OwnPix(keyType, key) }));
        }

        [Theory]
        [InlineData("RANDOM")]
        [InlineData("telefone")]
        [InlineData("evp")]
        [InlineData("")]
        [InlineData(null)]
        public async Task UnknownPixKeyTypeShouldBeInvalidSettings(string keyType)
        {
            await AssertInvalidAsync(BuildOwnSettings(new[] { OwnPix(keyType, "store@example.com") }));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public async Task EmptyPixBusinessNameShouldBeInvalidSettings(string businessName)
        {
            await AssertInvalidAsync(BuildOwnSettings(new[] { OwnPix(businessName: businessName) }));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public async Task EmptyPixCodeShouldBeInvalidSettings(string code)
        {
            await AssertInvalidAsync(BuildOwnSettings(new[] { OwnPix(code: code) }));
        }

        [Theory]
        [InlineData("123456789012345678901234567890")]
        [InlineData("2379338128600000000003000000004001843400000123456")]
        [InlineData("")]
        [InlineData(null)]
        public async Task BankSlipWithout47Or48DigitsShouldBeInvalidSettings(string code)
        {
            await AssertInvalidAsync(BuildOwnSettings(new[] { OwnBankSlip(code) }));
        }

        [Theory]
        [InlineData("PED #123")]
        [InlineData("123/2026")]
        [InlineData("pedido 1")]
        [InlineData(" A-77")]
        [InlineData("número")]
        [InlineData("123456789012345678901234567890123456")]
        public async Task ReferenceIdOutsideTheRuleShouldBeInvalidSettings(string referenceId)
        {
            await AssertInvalidAsync(BuildOwnSettings(referenceId: referenceId));
        }

        [Fact]
        public async Task ReferenceIdWithCheckoutShouldBeIgnored()
        {
            // Arrange
            var result = BuildResult();
            SetupCheckoutResult(result);
            var settings = BuildSettings();
            settings.ReferenceId = "PED #123";

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("sent");
            output["referenceId"].Value<string>().ShouldBe(result.ReferenceId);
        }

        [Fact]
        public async Task MerchantWithTheOwnProviderShouldBeInvalidSettings()
        {
            var settings = BuildOwnSettings();
            settings.Merchant = MerchantId;

            await AssertInvalidAsync(settings);
        }

        [Fact]
        public async Task StatusMessagesWithTheOwnProviderShouldBeInvalidSettings()
        {
            var method = OwnPix();
            method.StatusMessages = new PaymentStatusMessagesSettings { Mode = "default" };

            await AssertInvalidAsync(BuildOwnSettings(new[] { method }));
        }

        [Fact]
        public async Task MixedProvidersShouldBeInvalidSettings()
        {
            var link = OwnLink();
            link.Provider = CheckoutSettings.PROVIDER_CHECKOUT;

            await AssertInvalidAsync(BuildOwnSettings(new[] { link, OwnPix() }));
        }

        [Fact]
        public async Task CheckoutBlockWithAnOwnProviderMethodShouldBeInvalidSettings()
        {
            var methods = LinkAndPixMethods();
            methods[1].Provider = CheckoutSettings.PROVIDER_OWN;

            await AssertInvalidAsync(BuildSettings(methods: methods));
        }

        [Fact]
        public async Task MethodProviderEqualToTheBlockShouldBeAccepted()
        {
            // Arrange
            var link = OwnLink();
            link.Provider = CheckoutSettings.PROVIDER_OWN;

            // Act
            await GetTarget().ExecuteAsync(Context, BuildOwnSettings(new[] { link }), CancellationToken);

            // Assert
            GetOutput()["status"].Value<string>().ShouldBe("sent");
        }

        [Fact]
        public async Task ThreeMethodsShouldBeInvalidSettings()
        {
            await AssertInvalidAsync(BuildOwnSettings(new[] { OwnLink(), OwnPix(), OwnBankSlip() }));
        }

        [Fact]
        public async Task ZeroMethodsShouldBeInvalidSettings()
        {
            await AssertInvalidAsync(BuildOwnSettings(new PaymentMethodSettings[0]));
        }

        [Fact]
        public async Task RepeatedMethodShouldBeInvalidSettings()
        {
            await AssertInvalidAsync(BuildOwnSettings(new[] { OwnLink(), OwnLink("https://store.example/other") }));
        }

        [Fact]
        public async Task UnknownMethodShouldBeInvalidSettings()
        {
            await AssertInvalidAsync(BuildOwnSettings(new[] { new PaymentMethodSettings { PaymentMethod = "creditCard" } }));
        }

        [Theory]
        [InlineData("fisico")]
        [InlineData("Physical-Goods")]
        public async Task UnknownProductTypeShouldBeInvalidSettings(string type)
        {
            var settings = BuildOwnSettings();
            settings.Type = type;

            await AssertInvalidAsync(settings);
        }

        [Fact]
        public async Task NonBrlCurrencyShouldBeInvalidSettings()
        {
            var settings = BuildOwnSettings();
            settings.Currency = "USD";

            await AssertInvalidAsync(settings);
        }

        [Theory]
        [InlineData("")]
        [InlineData("  ")]
        [InlineData(null)]
        public async Task MissingMessageShouldBeInvalidSettings(string message)
        {
            var settings = BuildOwnSettings();
            settings.Message = message;

            await AssertInvalidAsync(settings);
        }

        [Theory]
        [InlineData("[]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":0},\"quantity\":1}]")]
        [InlineData("[{\"description\":\"T-shirt\",\"quantity\":1,\"amount\":49.9}]")]
        [InlineData("not json")]
        public async Task InvalidProductsShouldBeInvalidSettings(string products)
        {
            await AssertInvalidAsync(BuildOwnSettings(products: JValue.CreateString(products)));
        }

        [Fact]
        public async Task SettingsFromTheFlowJsonShouldBeValidatedWithoutException()
        {
            // Arrange
            var settings = JObject.Parse("{\"processSavedCardResponse\":false,\"provider\":\"ownProvider\",\"referenceId\":\"PED #1\",\"currency\":\"BRL\",\"message\":\"m\",\"products\":[{\"description\":\"T-shirt\",\"quantity\":1,\"amount\":4990}],\"paymentMethods\":[{\"paymentMethod\":\"paymentLink\",\"paymentLink\":\"https://store.example\"}]}");

            // Act
            var exception = await Record.ExceptionAsync(() => GetTarget().ExecuteAsync(Context, settings, CancellationToken));

            // Assert
            exception.ShouldBeNull();
            GetOutput()["errorCode"].Value<string>().ShouldBe("invalid_settings");
        }

        private async Task AssertInvalidAsync(CheckoutSettings settings)
        {
            // Act
            var exception = await Record.ExceptionAsync(() => GetTarget().ExecuteAsync(Context, settings, CancellationToken));

            // Assert
            exception.ShouldBeNull();
            await AssertNoPaymentCommandSentAsync();
            SentMessages.Count.ShouldBe(0);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("error");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            output["errorCode"].Value<string>().ShouldBe("invalid_settings");
        }
    }
}
