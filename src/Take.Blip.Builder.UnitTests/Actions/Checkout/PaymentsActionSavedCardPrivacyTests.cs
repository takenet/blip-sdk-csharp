using System.Linq;
using System.Threading.Tasks;
using Blip.Ai.Bot.Monitoring.Logging.Models;
using Lime.Protocol;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Shouldly;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentsActionSavedCardPrivacyTests : PaymentsActionTestsBase
    {
        private static readonly string[] SensitiveValues =
        {
            "5511999990000",
            PurchaseId,
            CardId,
            "T-shirt",
            "store@example.com",
            "Store A",
            "00020126580014br.gov.bcb.pix0136synthetic",
            "store.example",
            "23793",
            "A-77",
            "payment.example",
            "Your order details:",
            "cardápio"
        };

        [Fact]
        public async Task SavedCardOfferLogsShouldHoldOnlyUriMethodStatusAndTime()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            SetupLastCard();
            var settings = BuildSettings();
            settings.SavedCardOffer = true;

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            ActionLogs.Count.ShouldBe(2);
            AssertLog(ActionLogs[0], "/iris/payment/customer/last-card", "Set", "success");
            AssertLog(ActionLogs[1], "/iris/payment/link", "Set", "waiting");
        }

        [Fact]
        public async Task SavedCardPaymentLogShouldHoldOnlyUriMethodStatusAndTime()
        {
            // Arrange
            SetPending();
            SetupSavedCard();
            SetInputButton("PAY_ONE_CLICK_" + CardId);

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            ActionLogs.Count.ShouldBe(1);
            AssertLog(ActionLogs[0], "/iris/payment/saved-card", "Set", "success");
        }

        [Fact]
        public async Task SavedCardFailureLogShouldHoldOnlyTheStableCode()
        {
            // Arrange
            SetPending();
            SetupSavedCard(CommandStatus.Failure, new Reason { Code = 101, Description = "card_not_found " + CardId });
            SetInputButton("PAY_ONE_CLICK_" + CardId);

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            AssertLog(ActionLogs[0], "/iris/payment/saved-card", "Set", "dependency_unavailable");
        }

        [Fact]
        public async Task InBlock_DeleteLogsOnlyUriMethodStatusAndTime()
        {
            // Arrange
            SetNotice();
            SetPreviousOutput("sent");
            SetupDeleteResponse(new Command(EnvelopeId.NewId()) { Status = CommandStatus.Success });
            SetInputText("cardápio");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(JValue.CreateString("in_block")), CancellationToken);

            // Assert
            ActionLogs.Count.ShouldBe(1);
            AssertLog(ActionLogs[0], "/iris/payment/notification/{purchaseId}", "Delete", "success");
        }

        [Fact]
        public async Task OwnProviderShouldNotLogNorStoreAnythingSensitive()
        {
            // Act
            await GetTarget().ExecuteAsync(Context, BuildOwnSettings(new[] { OwnPix(), OwnBankSlip() }), CancellationToken);

            // Assert
            foreach (var log in ActionLogs)
            {
                AssertNoSensitiveValue(JsonConvert.SerializeObject(log.Data));
            }

            SetVariables.Keys.ShouldBe(new[] { "payment" });
            var output = GetOutput();
            output.Properties().Select(p => p.Name).ShouldBe(new[] { "status", "awaitInput", "checkoutId", "referenceId", "errorCode" });
            output["referenceId"].Value<string>().ShouldBe("A-77");
        }

        [Fact]
        public async Task ContextShouldKeepOnlyIdsAndTheLastFourDigits()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            SetupLastCard();
            var settings = BuildSettings();
            settings.SavedCardOffer = true;

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            SetVariables.Keys.OrderBy(k => k).ShouldBe(new[] { "payment", "paymentKey", "paymentPending" });
            var pending = JObject.Parse(SetVariables["paymentPending"]);
            pending.Properties().Select(p => p.Name).ShouldBe(new[] { "purchaseId", "cardId", "cardLastFourDigits" });
            SetVariables["paymentKey"].ShouldBe(LastRequest.IdempotencyKey);
            foreach (var value in SetVariables.Values)
            {
                value.ShouldNotContain("T-shirt");
                value.ShouldNotContain("5511999990000");
                value.ShouldNotContain("payment.example");
                value.ShouldNotContain("000201");
            }
        }

        [Fact]
        public void LegacyPendingCheckoutVariableShouldNotExist()
        {
            var constants = typeof(Take.Blip.Builder.Actions.Checkout.CheckoutAction).Assembly.GetTypes()
                .Where(t => t.Namespace != null && t.Namespace.StartsWith("Take.Blip.Builder.Actions.Checkout"))
                .SelectMany(t => t.GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
                .Where(f => f.IsLiteral && f.FieldType == typeof(string))
                .Select(f => (string)f.GetRawConstantValue());

            constants.ShouldNotContain("checkoutPending");
        }

        private static void AssertLog(LogInput log, string uri, string method, string status)
        {
            log.SensitiveData.ShouldBeNull();
            var data = (JObject)log.Data;
            data.Properties().Select(p => p.Name).OrderBy(n => n).ShouldBe(new[] { "elapsedMilliseconds", "method", "status", "uri" });
            data["uri"].Value<string>().ShouldBe(uri);
            data["method"].Value<string>().ShouldBe(method);
            data["status"].Value<string>().ShouldBe(status);
            AssertNoSensitiveValue(JsonConvert.SerializeObject(data));
        }

        private static void AssertNoSensitiveValue(string text)
        {
            foreach (var value in SensitiveValues)
            {
                text.ShouldNotContain(value);
            }
        }
    }
}
