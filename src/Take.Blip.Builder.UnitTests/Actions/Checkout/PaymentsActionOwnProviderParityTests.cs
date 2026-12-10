using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Shouldly;
using Take.Blip.Builder.Actions.Checkout.Settings;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    /// <summary>
    /// Compares the own provider order the action builds with the order the legacy block script builds for the same
    /// block. Intentional differences, applied to the legacy fixture before comparing:
    /// <list type="bullet">
    /// <item><c>recipient_type: individual</c> and <c>order.tax</c> zero are always sent, as in the Checkout order.</item>
    /// <item>The bank slip <c>digitable_line</c> is sent with digits only; the script sends it as typed.</item>
    /// <item>A random Pix key goes as <c>key_type</c> <c>EVP</c>; the script sends <c>RANDOM_KEY</c> (the fixture already holds <c>EVP</c>).</item>
    /// </list>
    /// Differences that only show up with other inputs are covered by the validation tests: an empty Pix key is rejected
    /// (the script uses the receiver name as the key), an order number outside the Meta rule is rejected, and an item
    /// name longer than 60 characters is cut.
    /// </summary>
    public class PaymentsActionOwnProviderParityTests : PaymentsActionTestsBase
    {
        private const string LegacyItems = "[{\"retailer_id\":\"sku-1\",\"name\":\"T-shirt\",\"amount\":{\"value\":49.9,\"offset\":100},\"quantity\":2}]";

        [Fact]
        public async Task OwnLinkShouldMatchTheLegacyBlock()
        {
            await AssertParityAsync(OwnLink(), "own-provider-v1-link.json");
        }

        [Fact]
        public async Task OwnPixShouldMatchTheLegacyBlock()
        {
            await AssertParityAsync(OwnPix("random", "123e4567-e89b-12d3-a456-426614174000"), "own-provider-v1-pix.json");
        }

        [Fact]
        public async Task OwnBankSlipShouldMatchTheLegacyBlock()
        {
            await AssertParityAsync(OwnBankSlip(), "own-provider-v1-bank-slip.json");
        }

        [Fact]
        public void PixFixtureShouldHoldEvpInsteadOfTheLegacyRandomKey()
        {
            var fixture = FixtureLoader.ReadObject("own-provider-v1-pix.json");

            fixture.SelectToken("interactive.action.parameters.payment_settings[0].pix_dynamic_code.key_type").Value<string>().ShouldBe("EVP");
            fixture.ToString().ShouldNotContain("RANDOM_KEY");
        }

        private async Task AssertParityAsync(PaymentMethodSettings method, string fixtureName)
        {
            // Arrange
            var settings = BuildOwnSettings(new[] { method }, "A-77", JValue.CreateString(LegacyItems));
            settings.Footer = "Thanks for buying!";
            var expected = ApplyIntentionalDifferences(FixtureLoader.ReadObject(fixtureName));

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            await AssertNoPaymentCommandSentAsync();
            var actual = SerializeDocument(SentMessages[0].Content);
            JToken.DeepEquals(actual, expected).ShouldBeTrue($"expected:\n{expected}\nactual:\n{actual}");
        }

        private static JObject ApplyIntentionalDifferences(JObject legacy)
        {
            legacy["recipient_type"] = "individual";
            var parameters = legacy.SelectToken("interactive.action.parameters");
            parameters["order"]["tax"] = new JObject { ["value"] = 0, ["offset"] = 100 };
            var boleto = parameters.SelectToken("payment_settings[0].boleto");
            if (boleto != null)
            {
                boleto["digitable_line"] = new string(System.Array.FindAll(boleto.Value<string>("digitable_line").ToCharArray(), char.IsDigit));
            }

            return legacy;
        }
    }
}
