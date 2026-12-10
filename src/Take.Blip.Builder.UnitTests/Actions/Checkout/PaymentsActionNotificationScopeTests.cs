using System;
using System.Threading;
using System.Threading.Tasks;
using Lime.Protocol;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Shouldly;
using Take.Blip.Builder.Actions.Checkout.Settings;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentsActionNotificationScopeTests : PaymentsActionTestsBase
    {
        private const string CheckoutId = "0b6e2c8f-91a4-4f3d-8e2b-5c7d9a1e3f60";

        [Theory]
        [InlineData("missing")]
        [InlineData("null")]
        [InlineData("\"until_24h\"")]
        public async Task Until24h_OrMissing_BehavesLikeToday(string scope)
        {
            // Arrange
            var settings = FixtureLoader.ReadObject("payment-settings-v0.2.without-notification-scope.json");
            settings.ContainsKey("notificationScope").ShouldBeFalse();
            if (scope != "missing")
            {
                settings["notificationScope"] = JToken.Parse(scope);
            }

            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            SentMessages.Count.ShouldBe(1);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("sent");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            DeletedVariables.ShouldContain("paymentKey");
            SetVariables.ShouldNotContainKey("paymentNotice");
        }

        [Fact]
        public async Task InBlock_AfterSent_WaitsForInput()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(notificationScope: JValue.CreateString("in_block")), CancellationToken);

            // Assert
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("sent");
            output["awaitInput"].Value<bool>().ShouldBeTrue();
            DeletedVariables.ShouldNotContain("paymentKey");
            SetVariables.ShouldContainKey("paymentKey");
            SetVariables["paymentKey"].ShouldBe(LastRequest.IdempotencyKey);
            SentMessages.Count.ShouldBe(1);
            var notice = JObject.Parse(SetVariables["paymentNotice"]);
            notice["purchaseId"].Value<string>().ShouldBe(CheckoutId);
        }

        [Fact]
        public async Task InBlock_LinkOutsideWhatsApp_WaitsForInput()
        {
            // Arrange
            SetContactDomain("0mn.io");
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(
                Context, BuildSettings(methods: LinkOnlyMethod(), notificationScope: JValue.CreateString("in_block")), CancellationToken);

            // Assert
            SentMessages[0].Content.ShouldBeOfType<Lime.Messaging.Contents.WebLink>();
            GetOutput()["awaitInput"].Value<bool>().ShouldBeTrue();
            SetVariables.ShouldContainKey("paymentNotice");
        }

        [Fact]
        public async Task InBlock_PaymentKeyAndNoticeExpireIn24Hours()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(notificationScope: JValue.CreateString("in_block")), CancellationToken);

            // Assert
            SetExpirations["paymentKey"].ShouldBe(TimeSpan.FromHours(24));
            SetExpirations["paymentNotice"].ShouldBe(TimeSpan.FromHours(24));
        }

        [Fact]
        public async Task InBlock_OnError_DoesNotWait()
        {
            // Arrange
            SetupCheckoutResult(null, CommandStatus.Failure, new Reason { Code = 101, Description = "seller_not_found" });

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(notificationScope: JValue.CreateString("in_block")), CancellationToken);

            // Assert
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("error");
            output["errorCode"].Value<string>().ShouldBe("seller_not_found");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            DeletedVariables.ShouldContain("paymentNotice");
            DeletedVariables.ShouldContain("paymentKey");
            SetVariables.ShouldNotContainKey("paymentNotice");
            SentMessages.Count.ShouldBe(0);
        }

        [Theory]
        [InlineData("\"IN_BLOCK\"")]
        [InlineData("\"always\"")]
        [InlineData("\"\"")]
        [InlineData("1")]
        [InlineData("true")]
        [InlineData("{}")]
        [InlineData("[]")]
        public async Task UnknownNotificationScope_IsInvalidSettings(string scopeJson)
        {
            // Arrange
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(notificationScope: JToken.Parse(scopeJson)), CancellationToken);

            // Assert
            await AssertNoCommandSentAsync();
            SentMessages.Count.ShouldBe(0);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("error");
            output["errorCode"].Value<string>().ShouldBe("invalid_settings");
            SetVariables.ShouldNotContainKey("paymentNotice");
        }
    }
}
