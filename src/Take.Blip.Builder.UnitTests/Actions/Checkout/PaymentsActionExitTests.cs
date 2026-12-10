using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Shouldly;
using Takenet.Iris.Messaging.Payment;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentsActionExitTests : PaymentsActionTestsBase
    {
        [Fact]
        public async Task ExitWithoutPendingShouldWriteFreeTextAndSendNothing()
        {
            // Arrange
            var settings = BuildSettings();
            settings.ProcessSavedCardResponse = true;

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            await CheckoutExtension.DidNotReceive().CreatePaymentCheckoutAsync(
                Arg.Any<PaymentCheckoutRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>());
            SentMessages.Count.ShouldBe(0);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("free_text");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            DeletedVariables.ShouldContain("paymentKey");
            DeletedVariables.ShouldContain("paymentPending");
            DeletedVariables.ShouldContain("paymentNotice");
        }

        [Fact]
        public async Task ExitWithAnyInputAndInBlockShouldWriteFreeTextAndSendNothing()
        {
            // Arrange
            var settings = BuildSettings(notificationScope: JValue.CreateString("in_block"));
            settings.ProcessSavedCardResponse = true;
            var metadata = new Dictionary<string, string> { { "#wa.interactive.button_reply.id", "ACCESS_PAYMENT_LINK" } };
            SetContactDomain(WhatsAppDomain, metadata);

            // Act
            var exception = await Record.ExceptionAsync(() => GetTarget().ExecuteAsync(Context, settings, CancellationToken));

            // Assert
            exception.ShouldBeNull();
            await AssertNoCommandSentAsync();
            await Sender.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default);
            GetOutput()["status"].Value<string>().ShouldBe("free_text");
            DeletedVariables.ShouldContain("paymentKey");
            DeletedVariables.ShouldContain("paymentNotice");
        }

        [Fact]
        public async Task ExitShouldIgnoreInvalidEntrySettings()
        {
            // Arrange
            var settings = BuildSettings(provider: "unknown", notificationScope: JValue.CreateString("always"));
            settings.ProcessSavedCardResponse = true;

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            await AssertNoCommandSentAsync();
            GetOutput()["status"].Value<string>().ShouldBe("free_text");
        }
    }
}
