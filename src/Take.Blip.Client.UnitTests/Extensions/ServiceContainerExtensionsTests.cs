using System.Threading;
using System.Threading.Tasks;
using Lime.Protocol;
using NSubstitute;
using Shouldly;
using Take.Blip.Client.Activation;
using Take.Blip.Client.Extensions;
using Take.Blip.Client.Extensions.Builder.Checkout;
using Takenet.Iris.Messaging.Payment;
using Xunit;

namespace Take.Blip.Client.UnitTests.Extensions
{
    public class ServiceContainerExtensionsTests
    {
        [Fact]
        public async Task RegisterExtensionsShouldResolveTheCheckoutExtensionWithTheRegisteredSender()
        {
            // Arrange
            var sender = Substitute.For<ISender>();
            var response = new Command(EnvelopeId.NewId()) { Status = CommandStatus.Success };
            sender.ProcessCommandAsync(Arg.Any<Command>(), Arg.Any<CancellationToken>()).Returns(response);
            var container = new TypeServiceProvider();
            container.RegisterService(typeof(ISender), sender);

            // Act
            container.RegisterExtensions();
            var extension = container.GetService<ICheckoutExtension>();

            // Assert
            extension.ShouldBeOfType<CheckoutExtension>();
            var result = await extension.CreatePaymentCheckoutAsync(new PaymentCheckoutRequest(), null, CancellationToken.None);
            result.ShouldBeSameAs(response);
            await sender.Received(1).ProcessCommandAsync(
                Arg.Is<Command>(c => c.Uri.ToString() == "/iris/payment/link"),
                Arg.Any<CancellationToken>());
        }
    }
}
