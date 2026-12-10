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
    }
}
