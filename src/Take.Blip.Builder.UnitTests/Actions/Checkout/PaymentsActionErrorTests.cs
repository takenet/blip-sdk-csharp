using System;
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
    public class PaymentsActionErrorTests : PaymentsActionTestsBase
    {
        private async Task<string> ExecuteAndGetErrorAsync(PaymentMethodSettings[] methods = null)
        {
            var exception = await Record.ExceptionAsync(() =>
                GetTarget().ExecuteAsync(Context, BuildSettings(methods: methods), CancellationToken));

            exception.ShouldBeNull();
            SentMessages.Count.ShouldBe(0);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("error");
            DeletedVariables.ShouldContain("paymentKey");
            DeletedVariables.ShouldContain("paymentPending");
            DeletedVariables.ShouldContain("paymentNotice");
            return output["errorCode"].Value<string>();
        }

        [Fact]
        public async Task StableFailureCodeShouldBeKept()
        {
            // Arrange
            SetupCheckoutResult(null, CommandStatus.Failure, new Reason { Code = 101, Description = "seller_not_found" });

            // Act + Assert
            (await ExecuteAndGetErrorAsync()).ShouldBe("seller_not_found");
        }

        [Fact]
        public async Task UnknownFailureCodeShouldMapToDependencyUnavailable()
        {
            // Arrange
            SetupCheckoutResult(null, CommandStatus.Failure, new Reason { Code = 101, Description = "something_unexpected" });

            // Act + Assert
            (await ExecuteAndGetErrorAsync()).ShouldBe("dependency_unavailable");
        }

        [Fact]
        public async Task TimeoutShouldMapToDependencyUnavailable()
        {
            // Arrange
            CheckoutExtension.CreatePaymentCheckoutAsync(
                    Arg.Any<PaymentCheckoutRequest>(), Arg.Any<System.Collections.Generic.IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns(async ci =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), ci.ArgAt<CancellationToken>(2));
                    return new Command(EnvelopeId.NewId()) { Status = CommandStatus.Success, Resource = BuildResult() };
                });
            var target = GetTarget(TimeSpan.FromMilliseconds(50));

            // Act
            var exception = await Record.ExceptionAsync(() => target.ExecuteAsync(Context, BuildSettings(), CancellationToken));

            // Assert
            exception.ShouldBeNull();
            GetOutput()["errorCode"].Value<string>().ShouldBe("dependency_unavailable");
            SentMessages.Count.ShouldBe(0);
        }

        [Fact]
        public async Task TransportErrorShouldMapToDependencyUnavailable()
        {
            // Arrange
            SetupCheckoutException(new InvalidOperationException("transport"));

            // Act + Assert
            (await ExecuteAndGetErrorAsync()).ShouldBe("dependency_unavailable");
        }

        [Fact]
        public async Task UnexpectedDocumentTypeShouldMapToDependencyUnavailable()
        {
            // Arrange
            var response = new Command(EnvelopeId.NewId())
            {
                Status = CommandStatus.Success,
                Resource = new Lime.Messaging.Contents.PlainText { Text = "unexpected" }
            };
            SetupCheckoutResponse(response);

            // Act + Assert
            (await ExecuteAndGetErrorAsync()).ShouldBe("dependency_unavailable");
        }

        [Fact]
        public async Task NullResponseShouldMapToDependencyUnavailable()
        {
            // Arrange
            SetupCheckoutResponse(null);

            // Act + Assert
            (await ExecuteAndGetErrorAsync()).ShouldBe("dependency_unavailable");
        }

        [Fact]
        public async Task FailureWithoutReasonShouldMapToDependencyUnavailable()
        {
            // Arrange
            SetupCheckoutResult(null, CommandStatus.Failure);

            // Act + Assert
            (await ExecuteAndGetErrorAsync()).ShouldBe("dependency_unavailable");
        }

        [Fact]
        public async Task JsonDocumentResponseShouldMapToDependencyUnavailable()
        {
            // Arrange
            var response = new Command(EnvelopeId.NewId())
            {
                Status = CommandStatus.Success,
                Resource = new JsonDocument(new System.Collections.Generic.Dictionary<string, object> { { "checkoutId", "x" } }, MediaType.Parse("application/vnd.iris.payment.checkout-result+json"))
            };
            SetupCheckoutResponse(response);

            // Act + Assert
            (await ExecuteAndGetErrorAsync()).ShouldBe("dependency_unavailable");
        }

        [Fact]
        public async Task LinkRequestedWithoutLinkShouldMapToDependencyUnavailable()
        {
            // Arrange
            SetupCheckoutResult(BuildResult(withLink: false));

            // Act + Assert
            (await ExecuteAndGetErrorAsync()).ShouldBe("dependency_unavailable");
        }

        [Fact]
        public async Task OrderDeliveryFailureShouldBecomeErrorWithoutException()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            Sender.SendMessageAsync(Arg.Any<Message>(), Arg.Any<CancellationToken>())
                .Returns<Task>(_ => throw new InvalidOperationException("delivery"));

            // Act
            var exception = await Record.ExceptionAsync(() => GetTarget().ExecuteAsync(Context, BuildSettings(), CancellationToken));

            // Assert
            exception.ShouldBeNull();
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("error");
            output["errorCode"].Value<string>().ShouldBe("dependency_unavailable");
            DeletedVariables.ShouldContain("paymentKey");
        }

        [Fact]
        public async Task PixRequestedWithNullPixShouldBePixCodeEmpty()
        {
            // Arrange
            SetupCheckoutResult(BuildResult(withPix: false));

            // Act + Assert
            (await ExecuteAndGetErrorAsync()).ShouldBe("pix_code_empty");
        }

        [Fact]
        public async Task PixRequestedWithoutCodeShouldBePixCodeEmpty()
        {
            // Arrange
            var result = BuildResult();
            result.Pix.Code = " ";
            SetupCheckoutResult(result);

            // Act + Assert
            (await ExecuteAndGetErrorAsync()).ShouldBe("pix_code_empty");
        }

        [Fact]
        public async Task PixRequestedWithoutMerchantNameShouldBePixCodeEmpty()
        {
            // Arrange
            var result = BuildResult();
            result.Pix.MerchantName = string.Empty;
            SetupCheckoutResult(result);

            // Act + Assert
            (await ExecuteAndGetErrorAsync()).ShouldBe("pix_code_empty");
        }

        [Fact]
        public async Task PixRequestedWithoutKeyShouldBePixCodeEmpty()
        {
            // Arrange
            var result = BuildResult();
            result.Pix.Key = string.Empty;
            SetupCheckoutResult(result);

            // Act + Assert
            (await ExecuteAndGetErrorAsync()).ShouldBe("pix_code_empty");
        }

        [Fact]
        public async Task CallerCancellationShouldLeaveThePaymentKeyWithA24HourExpiration()
        {
            // Arrange
            using (var callerSource = new CancellationTokenSource())
            {
                CheckoutExtension.CreatePaymentCheckoutAsync(
                        Arg.Any<PaymentCheckoutRequest>(), Arg.Any<System.Collections.Generic.IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                    .Returns<Command>(ci =>
                    {
                        callerSource.Cancel();
                        throw new OperationCanceledException(ci.ArgAt<CancellationToken>(2));
                    });

                // Act
                var exception = await Record.ExceptionAsync(() => GetTarget().ExecuteAsync(Context, BuildSettings(), callerSource.Token));

                // Assert
                exception.ShouldBeAssignableTo<OperationCanceledException>();
                SetVariables["paymentKey"].ShouldNotBeNullOrWhiteSpace();
                SetExpirations["paymentKey"].ShouldBe(TimeSpan.FromHours(24));
                DeletedVariables.ShouldNotContain("paymentKey");
                GetOutput().ShouldBeNull();
            }
        }

        [Fact]
        public async Task ReentryAfterCallerCancellationShouldReuseTheSameIdempotencyKey()
        {
            // Arrange
            using (var callerSource = new CancellationTokenSource())
            {
                CheckoutExtension.CreatePaymentCheckoutAsync(
                        Arg.Any<PaymentCheckoutRequest>(), Arg.Any<System.Collections.Generic.IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                    .Returns<Command>(ci =>
                    {
                        callerSource.Cancel();
                        throw new OperationCanceledException(ci.ArgAt<CancellationToken>(2));
                    });
                await Record.ExceptionAsync(() => GetTarget().ExecuteAsync(Context, BuildSettings(), callerSource.Token));
            }

            var firstKey = LastRequest.IdempotencyKey;
            SetPaymentKey(SetVariables["paymentKey"]);
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(), CancellationToken);

            // Assert
            LastRequest.IdempotencyKey.ShouldBe(firstKey);
            GetOutput()["status"].Value<string>().ShouldBe("sent");
        }
    }
}
