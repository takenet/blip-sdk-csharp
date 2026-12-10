using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lime.Protocol;
using NSubstitute;
using Shouldly;
using Take.Blip.Client;
using Take.Blip.Client.Extensions.Builder.Checkout;
using Takenet.Iris.Messaging.Payment;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class CheckoutExtensionTests : CancellationTokenTestsBase
    {
        private readonly ISender _sender;
        private Command _sentCommand;
        private CancellationToken _sentToken;

        public CheckoutExtensionTests()
        {
            _sender = Substitute.For<ISender>();
            _sender
                .ProcessCommandAsync(Arg.Any<Command>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    _sentCommand = ci.ArgAt<Command>(0);
                    _sentToken = ci.ArgAt<CancellationToken>(1);
                    return new Command(_sentCommand.Id) { Status = CommandStatus.Success };
                });
        }

        private const string PURCHASE_ID = "0b6e2c8f-91a4-4f3d-8e2b-5c7d9a1e3f60";

        private CheckoutExtension GetTarget() => new CheckoutExtension(_sender);

        private static PaymentCheckoutRequest BuildRequest() => new PaymentCheckoutRequest
        {
            ContractVersion = 1,
            IdempotencyKey = "6f0c2b1e9a514d8e8f0e3b7a2c9d1e44",
            ContactIdentity = "5511999990000@wa.gw.msging.net",
            Channel = PaymentCheckoutRequest.CHANNEL_WHATSAPP
        };

        [Fact]
        public async Task CreatePaymentCheckoutShouldSendSetLinkToThePaymentAddress()
        {
            // Arrange
            var request = BuildRequest();

            // Act
            await GetTarget().CreatePaymentCheckoutAsync(request, null, CancellationToken);

            // Assert
            _sentCommand.To.ToString().ShouldBe("postmaster@payment.msging.net");
            _sentCommand.Method.ShouldBe(CommandMethod.Set);
            _sentCommand.Uri.ToString().ShouldBe("/iris/payment/link");
            _sentCommand.Resource.ShouldBeSameAs(request);
            _sentCommand.Id.ShouldNotBeNullOrWhiteSpace();
            _sentToken.ShouldBe(CancellationToken);
        }

        [Fact]
        public async Task CreatePaymentCheckoutShouldCopyTheCommandMetadata()
        {
            // Arrange
            var metadata = new Dictionary<string, string>
            {
                { "#envelope.sendToServerRequired", "true" },
                { "custom", "value" }
            };

            // Act
            await GetTarget().CreatePaymentCheckoutAsync(BuildRequest(), metadata, CancellationToken);

            // Assert
            _sentCommand.Metadata.ShouldContainKeyAndValue("#envelope.sendToServerRequired", "true");
            _sentCommand.Metadata.ShouldContainKeyAndValue("custom", "value");
            _sentCommand.Metadata.ShouldNotBeSameAs(metadata);
        }

        [Fact]
        public async Task CreatePaymentCheckoutWithoutMetadataShouldSendNoMetadata()
        {
            // Act
            await GetTarget().CreatePaymentCheckoutAsync(BuildRequest(), new Dictionary<string, string>(), CancellationToken);

            // Assert
            _sentCommand.Metadata.ShouldBeNull();
        }

        [Fact]
        public async Task CreatePaymentCheckoutShouldReturnFailureWithoutThrowing()
        {
            // Arrange
            var failure = new Command(EnvelopeId.NewId())
            {
                Status = CommandStatus.Failure,
                Reason = new Reason { Code = 101, Description = "seller_not_found" }
            };
            _sender.ProcessCommandAsync(Arg.Any<Command>(), Arg.Any<CancellationToken>()).Returns(failure);

            // Act
            var response = await GetTarget().CreatePaymentCheckoutAsync(BuildRequest(), null, CancellationToken);

            // Assert
            response.ShouldBeSameAs(failure);
        }

        [Fact]
        public async Task EachCommandShouldHaveANewId()
        {
            // Arrange
            var target = GetTarget();

            // Act
            await target.CreatePaymentCheckoutAsync(BuildRequest(), null, CancellationToken);
            var firstId = _sentCommand.Id;
            await target.CreatePaymentCheckoutAsync(BuildRequest(), null, CancellationToken);

            // Assert
            _sentCommand.Id.ShouldNotBe(firstId);
        }

        [Fact]
        public async Task GetCustomerLastCardShouldSendSetLastCardWithTheMetadata()
        {
            // Arrange
            var request = new CustomerLastCardRequest { ContractVersion = 1, PurchaseId = PURCHASE_ID };
            var metadata = new Dictionary<string, string> { { "#envelope.sendToServerRequired", "true" } };

            // Act
            await GetTarget().GetCustomerLastCardAsync(request, metadata, CancellationToken);

            // Assert
            _sentCommand.To.ToString().ShouldBe("postmaster@payment.msging.net");
            _sentCommand.Method.ShouldBe(CommandMethod.Set);
            _sentCommand.Uri.ToString().ShouldBe("/iris/payment/customer/last-card");
            _sentCommand.Resource.ShouldBeSameAs(request);
            _sentCommand.Metadata.ShouldContainKeyAndValue("#envelope.sendToServerRequired", "true");
            _sentToken.ShouldBe(CancellationToken);
        }

        [Fact]
        public async Task PayWithSavedCardShouldSendSetSavedCardWithTheMetadata()
        {
            // Arrange
            var request = new SavedCardPaymentRequest
            {
                ContractVersion = 1,
                PurchaseId = PURCHASE_ID,
                CardId = "9f3e1c2a-7b4d-4e8f-a1b2-c3d4e5f60718",
                IdempotencyKey = "3c1d9e7a52b84f0e9a6d2b7c8e1f4a05"
            };
            var metadata = new Dictionary<string, string> { { "#envelope.sendToServerRequired", "true" } };

            // Act
            await GetTarget().PayWithSavedCardAsync(request, metadata, CancellationToken);

            // Assert
            _sentCommand.To.ToString().ShouldBe("postmaster@payment.msging.net");
            _sentCommand.Method.ShouldBe(CommandMethod.Set);
            _sentCommand.Uri.ToString().ShouldBe("/iris/payment/saved-card");
            _sentCommand.Resource.ShouldBeSameAs(request);
            _sentCommand.Metadata.ShouldContainKeyAndValue("#envelope.sendToServerRequired", "true");
            _sentToken.ShouldBe(CancellationToken);
        }

        [Fact]
        public async Task DeletePaymentNotificationAsync_SendsDeleteWithoutResource()
        {
            // Arrange
            var metadata = new Dictionary<string, string> { { "#envelope.sendToServerRequired", "true" } };

            // Act
            await GetTarget().DeletePaymentNotificationAsync(PURCHASE_ID, metadata, CancellationToken);

            // Assert
            _sentCommand.To.ToString().ShouldBe("postmaster@payment.msging.net");
            _sentCommand.Method.ShouldBe(CommandMethod.Delete);
            _sentCommand.Uri.ToString().ShouldBe("/iris/payment/notification/" + PURCHASE_ID);
            _sentCommand.Resource.ShouldBeNull();
            _sentCommand.Id.ShouldNotBeNullOrWhiteSpace();
            _sentCommand.Metadata.ShouldContainKeyAndValue("#envelope.sendToServerRequired", "true");
            _sentCommand.Metadata.ShouldNotBeSameAs(metadata);
            _sentToken.ShouldBe(CancellationToken);
        }

        [Fact]
        public async Task DeletePaymentNotificationShouldEscapeThePurchaseId()
        {
            // Act
            await GetTarget().DeletePaymentNotificationAsync("a/b?c", null, CancellationToken);

            // Assert
            _sentCommand.Uri.ToString().ShouldBe("/iris/payment/notification/a%2Fb%3Fc");
            _sentCommand.Metadata.ShouldBeNull();
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" ")]
        public void DeletePaymentNotificationWithoutPurchaseIdShouldThrowWithoutSending(string purchaseId)
        {
            // Act
            Should.Throw<System.ArgumentException>(() => { GetTarget().DeletePaymentNotificationAsync(purchaseId, null, CancellationToken); });

            // Assert
            _sentCommand.ShouldBeNull();
        }
    }
}
