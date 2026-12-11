using System.Collections.Generic;
using Shouldly;
using Take.Blip.Builder.Actions.Checkout;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentChannelResolverTests : PaymentsActionTestsBase
    {
        [Theory]
        [InlineData("wa.gw.msging.net", "whatsapp")]
        [InlineData("messenger.gw.msging.net", "messenger")]
        [InlineData("instagram.gw.msging.net", "instagram")]
        [InlineData("0mn.io", "blipchat")]
        [InlineData("some.other.domain", "other")]
        public void ResolveShouldMapChannelFromDomain(string domain, string expected)
        {
            // Arrange
            SetContactDomain(domain);

            // Act
            var channel = PaymentChannelResolver.Resolve(Context);

            // Assert
            channel.ShouldBe(expected);
        }

        [Fact]
        public void ResolveShouldUseTunnelOriginatorDomain()
        {
            // Arrange
            var metadata = new Dictionary<string, string>
            {
                { "#tunnel.originator", "5511999990000@wa.gw.msging.net" },
                { "#tunnel.owner", "owner@msging.net" }
            };
            SetContactDomain("tunnel.msging.net", metadata);

            // Act
            var channel = PaymentChannelResolver.Resolve(Context);

            // Assert
            channel.ShouldBe("whatsapp");
        }
    }
}
