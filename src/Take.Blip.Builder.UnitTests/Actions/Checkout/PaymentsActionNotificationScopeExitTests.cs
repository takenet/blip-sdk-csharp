using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lime.Protocol;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Shouldly;
using Take.Blip.Builder.Actions.Checkout.Settings;
using Takenet.Iris.Messaging.Payment;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentsActionNotificationScopeExitTests : PaymentsActionTestsBase
    {
        private const string PayButton = "PAY_ONE_CLICK_" + CardId;
        private static readonly JToken InBlock = JValue.CreateString("in_block");

        public PaymentsActionNotificationScopeExitTests()
        {
            SetPaymentKey(ExistingPaymentKey);
            SetupDeleteResponse(new Command(EnvelopeId.NewId()) { Status = CommandStatus.Success });
        }

        [Theory]
        [InlineData("sent")]
        [InlineData("card_payment_requested")]
        public async Task InBlock_FirstContactMessage_SendsDeleteAndLeavesBySuccessExit(string previousStatus)
        {
            // Arrange
            SetNotice();
            SetPreviousOutput(previousStatus);
            SetInputText("cardápio");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(InBlock), CancellationToken);

            // Assert
            DeletedNotifications.ShouldBe(new[] { PurchaseId });
            await CheckoutExtension.DidNotReceiveWithAnyArgs().PayWithSavedCardAsync(default, default, default);
            await AssertNoCommandSentAsync();
            SentMessages.Count.ShouldBe(0);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe(previousStatus);
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            output["checkoutId"].Value<string>().ShouldBe(PurchaseId);
            output["errorCode"].Type.ShouldBe(JTokenType.Null);
            DeletedVariables.ShouldContain("paymentNotice");
            DeletedVariables.ShouldContain("paymentKey");
            SetVariables.ShouldNotContainKey("paymentKey");
            SetVariables.ShouldNotContainKey("paymentNotice");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("free_text")]
        [InlineData("not json")]
        public async Task InBlock_UnreadablePreviousStatus_LeavesAsSent(string previous)
        {
            // Arrange
            SetNotice();
            SetVariable("payment", previous == null || previous == "not json" ? previous : "{\"status\":\"" + previous + "\"}");
            SetInputText("hi");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(InBlock), CancellationToken);

            // Assert
            DeletedNotifications.Count.ShouldBe(1);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("sent");
            output["checkoutId"].Value<string>().ShouldBe(PurchaseId);
        }

        [Fact]
        public async Task InBlock_TypedSavedCardTitle_OnlySendsDelete()
        {
            // Arrange
            SetNotice();
            SetPreviousOutput("card_payment_requested");
            SetInputText("Cartão final 1234");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(InBlock), CancellationToken);

            // Assert
            DeletedNotifications.ShouldBe(new[] { PurchaseId });
            await CheckoutExtension.DidNotReceiveWithAnyArgs().PayWithSavedCardAsync(default, default, default);
            GetOutput()["status"].Value<string>().ShouldBe("card_payment_requested");
        }

        [Fact]
        public async Task InBlock_RepeatedPayButtonAfterTheCardWasChosen_OnlySendsDelete()
        {
            // Arrange
            SetNotice();
            SetPreviousOutput("card_payment_requested");
            SetInputButton(PayButton);

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(InBlock), CancellationToken);

            // Assert
            DeletedNotifications.ShouldBe(new[] { PurchaseId });
            await CheckoutExtension.DidNotReceiveWithAnyArgs().PayWithSavedCardAsync(default, default, default);
            await AssertNoCommandSentAsync();
            GetOutput()["status"].Value<string>().ShouldBe("card_payment_requested");
        }

        public static IEnumerable<object[]> DeleteFailures()
        {
            foreach (var code in new[] { "checkout_not_found", "invalid_request", "not_allowed", "dependency_unavailable" })
            {
                yield return new object[] { code };
            }

            yield return new object[] { "timeout" };
            yield return new object[] { "transport" };
        }

        [Theory]
        [MemberData(nameof(DeleteFailures))]
        public async Task InBlock_DeleteFails_StillLeavesWithoutException(string failure)
        {
            // Arrange
            SetNotice();
            SetPreviousOutput("sent");
            SetInputText("oi");
            var target = SetupDeleteFailure(failure);

            // Act
            var exception = await Record.ExceptionAsync(() => target.ExecuteAsync(Context, BuildExitSettings(InBlock), CancellationToken));

            // Assert
            exception.ShouldBeNull();
            await CheckoutExtension.ReceivedWithAnyArgs(1).DeletePaymentNotificationAsync(default, default, default);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("sent");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            output["errorCode"].Type.ShouldBe(JTokenType.Null);
            DeletedVariables.ShouldContain("paymentNotice");
            DeletedVariables.ShouldContain("paymentKey");
        }

        [Theory]
        [MemberData(nameof(DeleteFailures))]
        public async Task InBlock_DeleteFailsOnTheOffer_StillGoesToFreeText(string failure)
        {
            // Arrange
            SetPending();
            SetInputText("quero falar com atendente");
            var target = SetupDeleteFailure(failure);

            // Act
            var exception = await Record.ExceptionAsync(() => target.ExecuteAsync(Context, BuildExitSettings(InBlock), CancellationToken));

            // Assert
            exception.ShouldBeNull();
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("free_text");
            output["errorCode"].Type.ShouldBe(JTokenType.Null);
        }

        [Fact]
        public async Task InBlock_FreeTextOnSavedCardOffer_SendsDelete()
        {
            // Arrange
            SetPending();
            SetNotice("11111111-2222-3333-4444-555555555555");
            SetInputText("quero falar com atendente");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(InBlock), CancellationToken);

            // Assert
            DeletedNotifications.ShouldBe(new[] { PurchaseId });
            await CheckoutExtension.DidNotReceiveWithAnyArgs().PayWithSavedCardAsync(default, default, default);
            await AssertNoCommandSentAsync();
            SentMessages.Count.ShouldBe(0);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("free_text");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            DeletedVariables.ShouldContain("paymentPending");
            DeletedVariables.ShouldContain("paymentKey");
            DeletedVariables.ShouldContain("paymentNotice");
        }

        [Fact]
        public async Task InBlock_OtherCardOnSavedCardOffer_SendsDelete()
        {
            // Arrange
            SetPending();
            SetInputButton("PAY_ONE_CLICK_00000000-0000-0000-0000-000000000000");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(InBlock), CancellationToken);

            // Assert
            DeletedNotifications.ShouldBe(new[] { PurchaseId });
            await CheckoutExtension.DidNotReceiveWithAnyArgs().PayWithSavedCardAsync(default, default, default);
            GetOutput()["status"].Value<string>().ShouldBe("free_text");
        }

        [Fact]
        public async Task InBlock_CardPaymentRequested_KeepsWaiting()
        {
            // Arrange
            SetPending();
            SetPreviousOutput("waiting");
            SetupSavedCard();
            SetInputButton(PayButton);

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(InBlock), CancellationToken);

            // Assert
            SavedCardRequests.Count.ShouldBe(1);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("card_payment_requested");
            output["awaitInput"].Value<bool>().ShouldBeTrue();
            AssertKeepsWaiting();
        }

        [Fact]
        public async Task InBlock_AccessPaymentLink_KeepsWaiting()
        {
            // Arrange
            SetPending();
            SetupCheckoutResult(BuildResult());
            SetInputButton("ACCESS_PAYMENT_LINK");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(InBlock), CancellationToken);

            // Assert
            LastRequest.IdempotencyKey.ShouldBe(ExistingPaymentKey);
            SentMessages.Count.ShouldBe(1);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("sent");
            output["awaitInput"].Value<bool>().ShouldBeTrue();
            AssertKeepsWaiting();
        }

        [Fact]
        public async Task InBlock_SavedCardFailure_IsErrorWithoutDelete()
        {
            // Arrange
            SetPending();
            SetupSavedCard(CommandStatus.Failure, new Reason { Code = 101, Description = "card_not_found" });
            SetInputButton(PayButton);

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(InBlock), CancellationToken);

            // Assert
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
            GetOutput()["errorCode"].Value<string>().ShouldBe("card_not_found");
            DeletedVariables.ShouldContain("paymentNotice");
        }

        [Fact]
        public async Task InBlock_WithoutOfferAndNotice_IsFreeTextWithoutDelete()
        {
            // Arrange
            SetInputText("hi");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(InBlock), CancellationToken);

            // Assert
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
            GetOutput()["status"].Value<string>().ShouldBe("free_text");
        }

        public static IEnumerable<object[]> Until24hSettings()
        {
            yield return new object[] { "until_24h", BuildExitSettings(JValue.CreateString("until_24h")) };
            yield return new object[] { "null", BuildExitSettings(JValue.CreateNull()) };
            var missing = FixtureLoader.ReadObject("payment-settings-v0.2.without-notification-scope.json").ToObject<CheckoutSettings>();
            missing.ProcessSavedCardResponse = true;
            yield return new object[] { "missing", missing };
        }

        [Theory]
        [MemberData(nameof(Until24hSettings))]
        public async Task Until24h_OrMissing_ExitSendsNoDelete(string scenario, CheckoutSettings settings)
        {
            // Arrange
            if (scenario == "missing")
            {
                settings.NotificationScope.ShouldBeNull();
            }

            SetPending();
            SetNotice();
            SetupSavedCard();

            // Act
            SetInputButton(PayButton);
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);
            var cardOutput = GetOutput();
            SetInputText("free text");
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);
            var freeTextOutput = GetOutput();
            SetVariable("paymentPending", null);
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
            cardOutput["status"].Value<string>().ShouldBe("card_payment_requested");
            cardOutput["awaitInput"].Value<bool>().ShouldBeFalse();
            freeTextOutput["status"].Value<string>().ShouldBe("free_text");
            GetOutput()["status"].Value<string>().ShouldBe("free_text");
            SetVariables.ShouldNotContainKey("paymentNotice");
            SetExpirations.ShouldNotContainKey("paymentKey");
        }

        [Fact]
        public async Task Until24h_AccessPaymentLink_DoesNotWait()
        {
            // Arrange
            SetPending();
            SetupCheckoutResult(BuildResult());
            SetInputButton("ACCESS_PAYMENT_LINK");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(JValue.CreateString("until_24h")), CancellationToken);

            // Assert
            GetOutput()["awaitInput"].Value<bool>().ShouldBeFalse();
            SetVariables.ShouldNotContainKey("paymentNotice");
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
        }

        [Theory]
        [InlineData("\"in_block\"")]
        [InlineData("\"always\"")]
        public async Task OwnProvider_IgnoresNotificationScope(string scopeJson)
        {
            // Arrange
            var entry = BuildOwnSettings();
            entry.NotificationScope = JToken.Parse(scopeJson);
            var exit = BuildOwnSettings();
            exit.NotificationScope = JToken.Parse(scopeJson);
            exit.ProcessSavedCardResponse = true;
            SetNotice();
            SetPending();

            // Act
            await GetTarget().ExecuteAsync(Context, entry, CancellationToken);
            var entryOutput = GetOutput();
            await GetTarget().ExecuteAsync(Context, exit, CancellationToken);

            // Assert
            await AssertNoPaymentCommandSentAsync();
            entryOutput["status"].Value<string>().ShouldBe("sent");
            entryOutput["awaitInput"].Value<bool>().ShouldBeFalse();
            GetOutput()["status"].Value<string>().ShouldBe("free_text");
            SentMessages.Count.ShouldBe(1);
        }

        [Fact]
        public async Task Delete_HasSendToServerRequiredMetadata()
        {
            // Arrange
            SetNotice();
            SetPreviousOutput("sent");
            SetInputText("hi");
            var token = default(CancellationToken);
            CheckoutExtension.DeletePaymentNotificationAsync(Arg.Any<string>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    token = ci.ArgAt<CancellationToken>(2);
                    return new Command(EnvelopeId.NewId()) { Status = CommandStatus.Success };
                });

            // Act
            var target = GetTarget();
            await target.ExecuteAsync(Context, BuildExitSettings(InBlock), CancellationToken);

            // Assert
            await CheckoutExtension.Received(1).DeletePaymentNotificationAsync(
                PurchaseId,
                Arg.Is<IDictionary<string, string>>(m => m["#envelope.sendToServerRequired"] == "true"),
                Arg.Any<CancellationToken>());
            token.CanBeCanceled.ShouldBeTrue();
            token.ShouldNotBe(CancellationToken);
            target.CommandTimeout.ShouldBe(TimeSpan.FromSeconds(10));
        }

        private Take.Blip.Builder.Actions.Checkout.CheckoutAction SetupDeleteFailure(string failure)
        {
            switch (failure)
            {
                case "timeout":
                    CheckoutExtension.DeletePaymentNotificationAsync(Arg.Any<string>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                        .Returns(async ci =>
                        {
                            await Task.Delay(Timeout.Infinite, ci.ArgAt<CancellationToken>(2));
                            return (Command)null;
                        });
                    return GetTarget(TimeSpan.FromMilliseconds(50));
                case "transport":
                    SetupDeleteException(new InvalidOperationException("transport"));
                    return GetTarget();
                default:
                    SetupDeleteResponse(new Command(EnvelopeId.NewId())
                    {
                        Status = CommandStatus.Failure,
                        Reason = new Reason { Code = 101, Description = failure }
                    });
                    return GetTarget();
            }
        }

        private void AssertKeepsWaiting()
        {
            SetVariables["paymentKey"].ShouldBe(ExistingPaymentKey);
            SetExpirations["paymentKey"].ShouldBe(TimeSpan.FromHours(24));
            var notice = JObject.Parse(SetVariables["paymentNotice"]);
            notice.Properties().ShouldHaveSingleItem().Name.ShouldBe("purchaseId");
            notice["purchaseId"].Value<string>().ShouldBe(PurchaseId);
            SetExpirations["paymentNotice"].ShouldBe(TimeSpan.FromHours(24));
            DeletedVariables.ShouldContain("paymentPending");
            DeletedVariables.ShouldNotContain("paymentKey");
            DeletedVariables.ShouldNotContain("paymentNotice");
        }
    }
}
