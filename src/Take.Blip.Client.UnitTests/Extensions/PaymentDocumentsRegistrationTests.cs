using System;
using Lime.Protocol;
using Lime.Protocol.Serialization;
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
