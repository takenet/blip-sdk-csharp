using System;
using Lime.Protocol;
using Lime.Protocol.Serialization;
using Lime.Protocol.Serialization.Newtonsoft;
using Shouldly;
using Take.Blip.Client.Extensions;
using Takenet.Iris.Messaging.Payment;
using Xunit;

namespace Take.Blip.Client.UnitTests.Extensions
{
    public class PaymentDocumentsRegistrationTests
    {
        private static IDocumentTypeResolver GetTarget()
        {
            return new DocumentTypeResolver().WithBlipDocuments();
        }

        [Fact]
        public void WithBlipDocumentsShouldNotThrow()
        {
            // Act
            var exception = Record.Exception(() => GetTarget());

            // Assert
            exception.ShouldBeNull();
        }

        [Fact]
        public void WithBlipDocumentsShouldResolveCheckoutResult()
        {
            // Arrange
            var resolver = GetTarget();

            // Act
            var resolved = resolver.TryGetTypeForMediaType(
                MediaType.Parse(PaymentCheckoutResult.MIME_TYPE), out var documentType);

            // Assert
            resolved.ShouldBeTrue();
            documentType.ShouldBe(typeof(PaymentCheckoutResult));
        }

        [Fact]
        public void CheckoutResultCommandShouldDeserializeToThePackageClass()
        {
            // Arrange
            var serializer = new EnvelopeSerializer(GetTarget());
            var json = "{\"id\":\"1\",\"from\":\"postmaster@payment.msging.net\",\"method\":\"set\",\"status\":\"success\","
                + "\"type\":\"application/vnd.iris.payment.checkout-result+json\","
                + "\"resource\":{\"contractVersion\":1,\"checkoutId\":\"0b6e2c8f-91a4-4f3d-8e2b-5c7d9a1e3f60\","
                + "\"referenceId\":\"0b6e2c8f91a44f3d8e2b5c7d9a1e3f60\",\"status\":\"created\"}}";

            // Act
            var command = (Command)serializer.Deserialize(json);

            // Assert
            var result = command.Resource.ShouldBeOfType<PaymentCheckoutResult>();
            result.ReferenceId.ShouldBe("0b6e2c8f91a44f3d8e2b5c7d9a1e3f60");
            PaymentCheckoutResult.MIME_TYPE.ShouldBe("application/vnd.iris.payment.checkout-result+json");
            CustomerLastCardResult.MIME_TYPE.ShouldBe("application/vnd.iris.payment.customer-last-card-result+json");
        }

        [Fact]
        public void WithBlipDocumentsShouldResolveCustomerLastCardResult()
        {
            // Arrange
            var resolver = GetTarget();

            // Act
            var resolved = resolver.TryGetTypeForMediaType(
                MediaType.Parse(CustomerLastCardResult.MIME_TYPE), out var documentType);

            // Assert
            resolved.ShouldBeTrue();
            documentType.ShouldBe(typeof(CustomerLastCardResult));
        }
    }
}
