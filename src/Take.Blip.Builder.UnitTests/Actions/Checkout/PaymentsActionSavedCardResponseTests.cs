using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lime.Protocol;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Shouldly;
using Takenet.Iris.Messaging.Payment;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentsActionSavedCardResponseTests : PaymentsActionTestsBase
    {
        private const string PayButton = "PAY_ONE_CLICK_" + CardId;

        public PaymentsActionSavedCardResponseTests()
        {
            SetPending();
            SetPaymentKey(ExistingPaymentKey);
            SetPreviousOutput("waiting");
        }

        [Fact]
        public async Task PayButtonShouldPayWithTheSavedCardOnce()
        {
            // Arrange
            SetupSavedCard();
            SetInputButton(PayButton, "wamid.HBgM-1");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            SavedCardRequests.Count.ShouldBe(1);
            var request = SavedCardRequests[0];
            request.ContractVersion.ShouldBe(1);
            request.PurchaseId.ShouldBe(PurchaseId);
            request.CardId.ShouldBe(CardId);
            request.IdempotencyKey.ShouldBe(ExpectedKey(PurchaseId, "wamid.HBgM-1"));
            LastCommandMetadata.ShouldContainKeyAndValue("#envelope.sendToServerRequired", "true");
            await AssertNoCommandSentAsync();
            SentMessages.Count.ShouldBe(0);

            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("card_payment_requested");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            output["checkoutId"].Value<string>().ShouldBe(PurchaseId);
            output["referenceId"].Value<string>().ShouldBe("0b6e2c8f91a44f3d8e2b5c7d9a1e3f60");
            output["errorCode"].Type.ShouldBe(JTokenType.Null);
            DeletedVariables.ShouldContain("paymentPending");
            DeletedVariables.ShouldContain("paymentKey");
            DeletedVariables.ShouldContain("paymentNotice");
            await CheckoutExtension.DidNotReceiveWithAnyArgs().DeletePaymentNotificationAsync(default, default, default);
        }

        [Fact]
        public async Task SameMessageShouldAlwaysGenerateTheSameKey()
        {
            // Arrange
            SetupSavedCard();
            SetInputButton(PayButton, "wamid.same");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            SavedCardRequests.Count.ShouldBe(2);
            SavedCardRequests[1].IdempotencyKey.ShouldBe(SavedCardRequests[0].IdempotencyKey);
        }

        [Fact]
        public async Task DifferentMessagesShouldGenerateDifferentKeys()
        {
            // Arrange
            SetupSavedCard();

            // Act
            SetInputButton(PayButton, "wamid.first");
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);
            SetInputButton(PayButton, "wamid.second");
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            SavedCardRequests[1].IdempotencyKey.ShouldNotBe(SavedCardRequests[0].IdempotencyKey);
        }

        [Fact]
        public async Task MessageWithoutIdShouldGenerateANewKeyEachTime()
        {
            // Arrange
            SetupSavedCard();
            SetInputButton(PayButton, null);

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            SavedCardRequests[0].IdempotencyKey.Length.ShouldBe(32);
            Guid.TryParseExact(SavedCardRequests[0].IdempotencyKey, "N", out _).ShouldBeTrue();
            SavedCardRequests[1].IdempotencyKey.ShouldNotBe(SavedCardRequests[0].IdempotencyKey);
        }

        [Theory]
        [InlineData("Cartão final 1234")]
        [InlineData("Outra forma")]
        [InlineData("PAY_ONE_CLICK_9f3e")]
        [InlineData("PAY_ONE_CLICK_9f3e1c2a-7b4d-4e8f-a1b2-c3d4e5f60718")]
        [InlineData("ACCESS_PAYMENT_LINK")]
        [InlineData("checkout:abc:saved-card")]
        public async Task TypedTextShouldNeverPayNorSendTheLink(string text)
        {
            // Arrange
            SetInputText(text);

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            await AssertNoPaymentCommandSentAsync();
            SentMessages.Count.ShouldBe(0);
            AssertFreeText();
        }

        [Theory]
        [InlineData("PAY_ONE_CLICK_00000000-0000-0000-0000-000000000000")]
        [InlineData("checkout:abc:saved-card")]
        [InlineData("checkout:abc:other")]
        [InlineData("SOMETHING_ELSE")]
        public async Task OtherButtonIdShouldBeFreeText(string buttonId)
        {
            // Arrange
            SetInputButton(buttonId);

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            await AssertNoPaymentCommandSentAsync();
            SentMessages.Count.ShouldBe(0);
            AssertFreeText();
        }

        [Fact]
        public async Task ExpiredOfferShouldBeFreeTextEvenWithThePayButton()
        {
            // Arrange
            SetVariable("paymentPending", null);
            SetInputButton(PayButton);

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            await AssertNoPaymentCommandSentAsync();
            AssertFreeText();
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("[]")]
        [InlineData("{\"purchaseId\":\"0b6e2c8f-91a4-4f3d-8e2b-5c7d9a1e3f60\"}")]
        [InlineData("{\"cardId\":\"9f3e1c2a-7b4d-4e8f-a1b2-c3d4e5f60718\"}")]
        public async Task UnreadableOfferShouldBeFreeText(string pending)
        {
            // Arrange
            SetVariable("paymentPending", pending);
            SetInputButton(PayButton);

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            await AssertNoPaymentCommandSentAsync();
            AssertFreeText();
        }

        [Fact]
        public async Task InteractiveJsonButtonReplyShouldBeReadById()
        {
            // Arrange
            SetupSavedCard();
            var content = new JsonDocument(MediaType.ApplicationJson)
            {
                ["type"] = "interactive",
                ["interactive"] = new JObject
                {
                    ["type"] = "button_reply",
                    ["button_reply"] = new JObject { ["id"] = PayButton, ["title"] = "Cartão final 1234" }
                }
            };
            SetInputMessage(WhatsAppDomain, content, null, "wamid.json");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            SavedCardRequests.Count.ShouldBe(1);
            GetOutput()["status"].Value<string>().ShouldBe("card_payment_requested");
        }

        [Fact]
        public async Task InteractiveJsonButtonReplyAsNestedDocumentsShouldBeReadById()
        {
            // Arrange
            SetupSavedCard();
            var content = new JsonDocument(MediaType.ApplicationJson)
            {
                ["type"] = "interactive",
                ["interactive"] = new Dictionary<string, object>
                {
                    ["button_reply"] = new Dictionary<string, object> { ["id"] = "ACCESS_PAYMENT_LINK" }
                }
            };
            SetInputMessage(WhatsAppDomain, content, null, "wamid.json");
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            await CheckoutExtension.ReceivedWithAnyArgs(1).CreatePaymentCheckoutAsync(default, default, default);
            GetOutput()["status"].Value<string>().ShouldBe("sent");
        }

        public static IEnumerable<object[]> NotAButtonReply()
        {
            yield return new object[] { new JsonDocument(MediaType.ApplicationJson) { ["type"] = "text", ["interactive"] = new JObject { ["button_reply"] = new JObject { ["id"] = PayButton } } } };
            yield return new object[] { new JsonDocument(MediaType.ApplicationJson) { ["button_reply"] = new JObject { ["id"] = PayButton } } };
            yield return new object[] { new JsonDocument(MediaType.ApplicationJson) { ["id"] = PayButton } };
            yield return new object[] { new JsonDocument(MediaType.ApplicationJson) { ["type"] = "interactive", ["interactive"] = new JObject { ["button_reply"] = new JObject { ["title"] = "Cartão final 1234" } } } };
            yield return new object[] { new JsonDocument(MediaType.Parse("application/vnd.example+json")) { ["type"] = "interactive", ["interactive"] = new JObject { ["button_reply"] = new JObject { ["id"] = PayButton } } } };
            yield return new object[] { new Lime.Messaging.Contents.Reply { Replied = new DocumentContainer { Value = new Lime.Messaging.Contents.PlainText { Text = PayButton } } } };
        }

        [Theory]
        [MemberData(nameof(NotAButtonReply))]
        public async Task ContentThatIsNotAButtonReplyShouldBeFreeText(Document content)
        {
            // Arrange
            SetInputMessage(WhatsAppDomain, content, null, "wamid.other");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            await AssertNoPaymentCommandSentAsync();
            AssertFreeText();
        }

        [Fact]
        public async Task AccessPaymentLinkShouldResendTheLinkWithTheSamePaymentKey()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            SetInputButton("ACCESS_PAYMENT_LINK", title: "Outra forma");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            LastRequest.IdempotencyKey.ShouldBe(ExistingPaymentKey);
            LastCommandMetadata.ShouldContainKeyAndValue("#envelope.sendToServerRequired", "true");
            await CheckoutExtension.DidNotReceiveWithAnyArgs().GetCustomerLastCardAsync(default, default, default);
            await CheckoutExtension.DidNotReceiveWithAnyArgs().PayWithSavedCardAsync(default, default, default);
            SentMessages.Count.ShouldBe(1);
            var order = SerializeDocument(SentMessages[0].Content);
            order.SelectToken("interactive.type").Value<string>().ShouldBe("order_details");
            order.SelectToken("interactive.action.parameters.payment_settings[0].payment_link.uri").Value<string>().ShouldBe("https://payment.example/checkout");

            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("sent");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            DeletedVariables.ShouldContain("paymentPending");
            DeletedVariables.ShouldContain("paymentKey");
            DeletedVariables.ShouldContain("paymentNotice");
            SetVariables.ShouldNotContainKey("paymentKey");
        }

        [Fact]
        public async Task AccessPaymentLinkFailureShouldBeErrorWithoutException()
        {
            // Arrange
            SetupCheckoutResult(null, CommandStatus.Failure, new Reason { Code = 101, Description = "checkout_not_found" });
            SetInputButton("ACCESS_PAYMENT_LINK");

            // Act
            var exception = await Record.ExceptionAsync(() => GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken));

            // Assert
            exception.ShouldBeNull();
            SentMessages.Count.ShouldBe(0);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("error");
            output["errorCode"].Value<string>().ShouldBe("checkout_not_found");
            DeletedVariables.ShouldContain("paymentPending");
            DeletedVariables.ShouldContain("paymentKey");
        }

        [Fact]
        public async Task AccessPaymentLinkWithInvalidSettingsShouldBeInvalidSettings()
        {
            // Arrange
            SetInputButton("ACCESS_PAYMENT_LINK");
            var settings = BuildExitSettings();
            settings.Merchant = null;

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            await AssertNoPaymentCommandSentAsync();
            GetOutput()["errorCode"].Value<string>().ShouldBe("invalid_settings");
        }

        [Theory]
        [InlineData("card_not_found", "card_not_found")]
        [InlineData("checkout_not_found", "checkout_not_found")]
        [InlineData("not_allowed", "not_allowed")]
        [InlineData("something_new", "dependency_unavailable")]
        [InlineData(null, "dependency_unavailable")]
        public async Task SavedCardFailureShouldBeErrorWithoutException(string description, string expected)
        {
            // Arrange
            SetupSavedCard(CommandStatus.Failure, description == null ? null : new Reason { Code = 101, Description = description });
            SetInputButton(PayButton);

            // Act
            var exception = await Record.ExceptionAsync(() => GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken));

            // Assert
            exception.ShouldBeNull();
            AssertSavedCardError(expected);
        }

        [Fact]
        public async Task SavedCardUnexpectedDocumentShouldBeDependencyUnavailable()
        {
            // Arrange
            SetupSavedCard(resource: new JsonDocument());
            SetInputButton(PayButton);

            // Act
            await GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            AssertSavedCardError("dependency_unavailable");
        }

        [Fact]
        public async Task SavedCardTransportErrorShouldBeDependencyUnavailable()
        {
            // Arrange
            CheckoutExtension.PayWithSavedCardAsync(
                    Arg.Any<SavedCardPaymentRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns<Command>(_ => throw new InvalidOperationException("transport"));
            SetInputButton(PayButton);

            // Act
            var exception = await Record.ExceptionAsync(() => GetTarget().ExecuteAsync(Context, BuildExitSettings(), CancellationToken));

            // Assert
            exception.ShouldBeNull();
            AssertSavedCardError("dependency_unavailable");
        }

        [Fact]
        public async Task SavedCardTimeoutShouldBeDependencyUnavailable()
        {
            // Arrange
            CheckoutExtension.PayWithSavedCardAsync(
                    Arg.Any<SavedCardPaymentRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns(async ci =>
                {
                    await Task.Delay(Timeout.Infinite, ci.ArgAt<CancellationToken>(2));
                    return (Command)null;
                });
            SetInputButton(PayButton);

            // Act
            await GetTarget(TimeSpan.FromMilliseconds(50)).ExecuteAsync(Context, BuildExitSettings(), CancellationToken);

            // Assert
            AssertSavedCardError("dependency_unavailable");
        }

        [Fact]
        public async Task ExitWithTheOwnProviderShouldBeFreeTextWithoutReadingTheOffer()
        {
            // Arrange
            var settings = BuildOwnSettings();
            settings.ProcessSavedCardResponse = true;
            SetInputButton(PayButton);

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            await AssertNoPaymentCommandSentAsync();
            AssertFreeText();
        }

        private void AssertSavedCardError(string errorCode)
        {
            SentMessages.Count.ShouldBe(0);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("error");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            output["errorCode"].Value<string>().ShouldBe(errorCode);
            DeletedVariables.ShouldContain("paymentPending");
            DeletedVariables.ShouldContain("paymentKey");
            DeletedVariables.ShouldContain("paymentNotice");
        }

        private void AssertFreeText()
        {
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("free_text");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            DeletedVariables.ShouldContain("paymentPending");
            DeletedVariables.ShouldContain("paymentKey");
            DeletedVariables.ShouldContain("paymentNotice");
        }

        private static string ExpectedKey(string purchaseId, string messageId)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(purchaseId + ":" + messageId));
                return new Guid(hash.AsSpan(0, 16)).ToString("N");
            }
        }
    }
}
