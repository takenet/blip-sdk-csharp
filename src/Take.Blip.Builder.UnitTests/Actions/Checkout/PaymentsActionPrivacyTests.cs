using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentsActionPrivacyTests : PaymentsActionTestsBase
    {
        private static readonly string[] SensitiveValues =
        {
            "5511999990000",
            "payment.example",
            "000201...",
            "Store A",
            "12345678000199",
            "T-shirt",
            "Your order details:",
            "We got your Pix!",
            "payment.msging.net"
        };

        [Fact]
        public async Task LogShouldContainOnlyUriMethodStatusAndElapsed()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(), CancellationToken);

            // Assert
            ActionLogs.Count.ShouldBeGreaterThan(0);
            var log = ActionLogs[ActionLogs.Count - 1];
            log.SensitiveData.ShouldBeNull();

            var data = (JObject)log.Data;
            data["uri"].Value<string>().ShouldBe("/iris/payment/link");
            data["method"].Value<string>().ShouldBe("Set");
            data["status"].Value<string>().ShouldBe("sent");
            data["elapsedMilliseconds"].ShouldNotBeNull();

            var dataText = JsonConvert.SerializeObject(data);
            foreach (var value in SensitiveValues)
            {
                dataText.ShouldNotContain(value);
            }
        }

        [Fact]
        public async Task ErrorLogShouldContainOnlyUriMethodStatusAndElapsed()
        {
            // Arrange
            SetupCheckoutException(new InvalidOperationException("Store A 5511999990000 https://payment.example/checkout"));

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(), CancellationToken);

            // Assert
            ActionLogs.Count.ShouldBe(1);
            ActionLogs[0].SensitiveData.ShouldBeNull();
            var data = (JObject)ActionLogs[0].Data;
            data["status"].Value<string>().ShouldBe("dependency_unavailable");
            var dataText = JsonConvert.SerializeObject(data);
            foreach (var value in SensitiveValues)
            {
                dataText.ShouldNotContain(value);
            }

            BlipLogger.DidNotReceiveWithAnyArgs().ErrorEvents(default, default);
        }

        [Theory]
        [InlineData("until_24h")]
        [InlineData("in_block")]
        public async Task ContextShouldStoreOnlyIds(string scope)
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            var products = JValue.CreateString("[{\"retailer_id\":\"1\",\"name\":\"T-shirt\",\"amount\":{\"value\":49.9,\"offset\":100},\"quantity\":2}]");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(products: products, notificationScope: JValue.CreateString(scope)), CancellationToken);

            // Assert
            var allowed = new[] { "payment", "paymentKey", "paymentNotice" };
            foreach (var variable in SetVariables)
            {
                allowed.ShouldContain(variable.Key);
                foreach (var sensitive in SensitiveValues)
                {
                    variable.Value.ShouldNotContain(sensitive);
                }
            }

            var output = GetOutput();
            output.Properties().Select(p => p.Name).ShouldBe(new[] { "status", "awaitInput", "checkoutId", "referenceId", "errorCode" });
        }

        [Fact]
        public async Task InBlock_PaymentNoticeHoldsOnlyPurchaseId()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(notificationScope: JValue.CreateString("in_block")), CancellationToken);

            // Assert
            var notice = JObject.Parse(SetVariables["paymentNotice"]);
            notice.Properties().Count().ShouldBe(1);
            notice["purchaseId"].Value<string>().ShouldBe("0b6e2c8f-91a4-4f3d-8e2b-5c7d9a1e3f60");
        }
    }
}
