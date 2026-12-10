using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lime.Protocol;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Shouldly;
using Take.Blip.Builder.Actions.Checkout;
using Take.Blip.Builder.Actions.Checkout.Settings;
using Takenet.Iris.Messaging.Payment;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentsActionCheckoutTests : PaymentsActionTestsBase
    {
        private static JObject ToJObject(Document content)
        {
            return JObject.Parse(JsonConvert.SerializeObject(content));
        }

        [Fact]
        public async Task EntryOnWhatsAppShouldSendCommandAndWriteSent()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            var target = GetTarget();

            // Act
            await target.ExecuteAsync(Context, BuildSettings(), CancellationToken);

            // Assert
            await CheckoutExtension.Received(1).CreatePaymentCheckoutAsync(
                Arg.Any<PaymentCheckoutRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>());
            SentMessages.Count.ShouldBe(1);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("sent");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            output["checkoutId"].Value<string>().ShouldBe("0b6e2c8f-91a4-4f3d-8e2b-5c7d9a1e3f60");
            DeletedVariables.ShouldContain("paymentKey");
        }

        [Fact]
        public async Task EntryShouldCarrySendToServerMetadata()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(), CancellationToken);

            // Assert
            LastCommandMetadata.ShouldContainKey("#envelope.sendToServerRequired");
            LastCommandMetadata["#envelope.sendToServerRequired"].ShouldBe("true");
        }

        [Fact]
        public async Task EntryShouldBuildRequestMatchingFixture()
        {
            // Arrange
            var fixture = FixtureLoader.ReadObject("PaymentCheckoutRequest.full.json");
            SetPaymentKey(fixture["idempotencyKey"].Value<string>());
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(), CancellationToken);

            // Assert
            var actual = SerializeDocument(LastRequest);
            JToken.DeepEquals(actual, fixture).ShouldBeTrue($"Actual: {actual.ToString(Formatting.None)}");
            LastRequest.GetMediaType().ToString().ShouldBe("application/vnd.iris.payment.checkout-request+json");
        }

        [Fact]
        public async Task EntryRequestShouldNotCarryContactPersonalData()
        {
            // Arrange
            var allowed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in FixtureLoader.ReadObject("PaymentCheckoutRequest.full.json").Properties())
            {
                allowed.Add(property.Name);
            }

            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(), CancellationToken);

            // Assert
            foreach (var property in SerializeDocument(LastRequest).Properties())
            {
                allowed.ShouldContain(property.Name);
            }

            LastRequest.ContactIdentity.ShouldBe(ContactIdentity);
        }

        [Fact]
        public async Task EntryOrderShouldUseReferenceIdFromResultFixture()
        {
            // Arrange
            var result = ReadResultFixture();
            SetupCheckoutResult(result);

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(), CancellationToken);

            // Assert
            var parameters = ToJObject(SentMessages[0].Content).SelectToken("interactive.action.parameters");
            parameters["reference_id"].Value<string>().ShouldBe(result.ReferenceId);
            parameters["reference_id"].Value<string>().Length.ShouldBe(32);
            parameters.SelectToken("payment_settings[0].payment_link.uri").Value<string>().ShouldBe(result.PaymentLink);
            GetOutput()["referenceId"].Value<string>().ShouldBe(result.ReferenceId);
        }

        [Theory]
        [InlineData("link", "payment_link")]
        [InlineData("pix", "pix")]
        [InlineData("both", "payment_link,pix")]
        public async Task EntryShouldRequestOnlyConfiguredMethods(string configured, string expected)
        {
            // Arrange
            var methods = configured == "link" ? LinkOnlyMethod() : configured == "pix" ? PixOnlyMethod() : LinkAndPixMethods();
            SetupCheckoutResult(BuildResult(withPix: configured != "link", withLink: configured != "pix"));

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(methods: methods), CancellationToken);

            // Assert
            string.Join(",", LastRequest.PaymentMethods).ShouldBe(expected);
            var paymentSettings = (JArray)ToJObject(SentMessages[0].Content).SelectToken("interactive.action.parameters.payment_settings");
            paymentSettings.Count.ShouldBe(LastRequest.PaymentMethods.Length);
            GetOutput()["status"].Value<string>().ShouldBe("sent");
        }

        [Theory]
        [InlineData(" 49.9", 4990L)]
        [InlineData("1e2", 10000L)]
        public async Task EntryShouldReadLegacyTextValueWithSpacesOrExponentLikeTheLegacyBlock(string value, long cents)
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            var items = new JArray(new JObject
            {
                ["retailer_id"] = "1",
                ["name"] = "T-shirt",
                ["amount"] = new JObject { ["value"] = value, ["offset"] = 100 },
                ["quantity"] = 2
            });

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(products: JValue.CreateString(items.ToString())), CancellationToken);

            // Assert
            LastRequest.Items[0].Amount.ShouldBe(cents);
            ToJObject(SentMessages[0].Content).SelectToken("interactive.action.parameters.total_amount.value").Value<long>().ShouldBe(cents * 2);
        }

        [Fact]
        public async Task EntryShouldReadContractItemsFromVariableText()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            var products = JValue.CreateString("[{\"description\":\"T-shirt\",\"quantity\":2,\"amount\":4990}]");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(products: products), CancellationToken);

            // Assert
            LastRequest.Items.Length.ShouldBe(1);
            LastRequest.Items[0].Description.ShouldBe("T-shirt");
            LastRequest.Items[0].Quantity.ShouldBe(2);
            LastRequest.Items[0].Amount.ShouldBe(4990L);
            ToJObject(SentMessages[0].Content).SelectToken("interactive.action.parameters.total_amount.value").Value<long>().ShouldBe(9980L);
        }

        [Theory]
        [InlineData("49.9", 2, 4990L, 9980L)]
        [InlineData("100", 1, 10000L, 10000L)]
        [InlineData("0.125", 1, 13L, 13L)]
        public async Task EntryShouldConvertLegacyValuesInReaisToOrderTotals(string value, int quantity, long cents, long total)
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            var products = JValue.CreateString(
                $"[{{\"retailer_id\":\"1\",\"name\":\"Camiseta\",\"amount\":{{\"value\":{value},\"offset\":100}},\"quantity\":{quantity}}}]");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(products: products), CancellationToken);

            // Assert
            LastRequest.Items[0].Description.ShouldBe("Camiseta");
            LastRequest.Items[0].Quantity.ShouldBe(quantity);
            LastRequest.Items[0].Amount.ShouldBe(cents);
            var parameters = ToJObject(SentMessages[0].Content).SelectToken("interactive.action.parameters");
            parameters.SelectToken("total_amount.value").Value<long>().ShouldBe(total);
            parameters.SelectToken("total_amount.offset").Value<int>().ShouldBe(100);
            parameters.SelectToken("order.subtotal.value").Value<long>().ShouldBe(total);
            parameters.SelectToken("order.items[0].amount.value").Value<long>().ShouldBe(cents);
            parameters.SelectToken("order.items[0].amount.offset").Value<int>().ShouldBe(100);
        }

        [Fact]
        public async Task EntryShouldReadLegacyTextValueAsNumber()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            var products = JValue.CreateString("[{\"name\":\"T-shirt\",\"amount\":{\"value\":\"49.9\",\"offset\":1}}]");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(products: products), CancellationToken);

            // Assert
            LastRequest.Items[0].Amount.ShouldBe(4990L);
            LastRequest.Items[0].Quantity.ShouldBe(1);
            ToJObject(SentMessages[0].Content).SelectToken("interactive.action.parameters.order.items[0].retailer_id").Value<string>().ShouldBe("0");
        }

        [Fact]
        public async Task EntryShouldSendOrderDetailsWithBothMethods()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            var products = JValue.CreateString("[{\"retailer_id\":\"1\",\"name\":\"T-shirt\",\"amount\":{\"value\":49.9,\"offset\":100},\"quantity\":2}]");
            var settings = BuildSettings(products: products);

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            var expected = JObject.Parse(@"{
              ""recipient_type"": ""individual"",
              ""type"": ""interactive"",
              ""interactive"": {
                ""type"": ""order_details"",
                ""body"": { ""text"": ""Your order details:"" },
                ""action"": {
                  ""name"": ""review_and_pay"",
                  ""parameters"": {
                    ""reference_id"": ""0b6e2c8f91a44f3d8e2b5c7d9a1e3f60"",
                    ""type"": ""digital-goods"",
                    ""payment_type"": ""br"",
                    ""payment_settings"": [
                      { ""type"": ""payment_link"", ""payment_link"": { ""uri"": ""https://payment.example/checkout"" } },
                      { ""type"": ""pix_dynamic_code"", ""pix_dynamic_code"": { ""code"": ""000201..."", ""merchant_name"": ""Store A"", ""key"": ""12345678000199"", ""key_type"": ""CNPJ"" } }
                    ],
                    ""currency"": ""BRL"",
                    ""total_amount"": { ""value"": 9980, ""offset"": 100 },
                    ""order"": {
                      ""status"": ""pending"",
                      ""tax"": { ""value"": 0, ""offset"": 100 },
                      ""items"": [ { ""retailer_id"": ""1"", ""name"": ""T-shirt"", ""amount"": { ""value"": 4990, ""offset"": 100 }, ""quantity"": 2 } ],
                      ""subtotal"": { ""value"": 9980, ""offset"": 100 }
                    }
                  }
                }
              }
            }");

            var actual = ToJObject(SentMessages[0].Content);
            JToken.DeepEquals(actual, expected).ShouldBeTrue($"Actual: {actual.ToString(Formatting.None)}");
        }

        [Fact]
        public async Task ReentryWithPaymentKeyShouldReuseIdempotencyKey()
        {
            // Arrange
            SetPaymentKey("existing-key");
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(), CancellationToken);

            // Assert
            LastRequest.IdempotencyKey.ShouldBe("existing-key");
        }

        [Fact]
        public async Task NewPaymentKeyShouldBeWrittenWithA24HourExpiration()
        {
            // Arrange
            CheckoutExtension.CreatePaymentCheckoutAsync(
                    Arg.Any<PaymentCheckoutRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    SetExpirations["paymentKey"].ShouldBe(TimeSpan.FromHours(24));
                    SetVariables["paymentKey"].ShouldBe(ci.ArgAt<PaymentCheckoutRequest>(0).IdempotencyKey);
                    return new Command(EnvelopeId.NewId()) { Status = CommandStatus.Success, Resource = BuildResult() };
                });

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(), CancellationToken);

            // Assert
            GetOutput()["status"].Value<string>().ShouldBe("sent");
            DeletedVariables.ShouldContain("paymentKey");
        }

        [Fact]
        public async Task EntryShouldTruncateItemNameInOrderButSendFullNameInRequest()
        {
            // Arrange
            var longName = new string('A', 75);
            SetupCheckoutResult(BuildResult());
            var products = JValue.CreateString($"[{{\"retailer_id\":\"1\",\"name\":\"{longName}\",\"amount\":{{\"value\":49.9}},\"quantity\":1}}]");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(products: products), CancellationToken);

            // Assert
            LastRequest.Items[0].Description.ShouldBe(longName);
            var itemName = ToJObject(SentMessages[0].Content)
                .SelectToken("interactive.action.parameters.order.items[0].name").Value<string>();
            itemName.ShouldBe(longName.Substring(0, 60));
        }

        [Fact]
        public async Task EntryShouldNotSplitAnEmojiWhenTruncatingItemName()
        {
            // Arrange
            var name = new string('A', 59) + "\U0001F600" + "tail";
            SetupCheckoutResult(BuildResult());
            var products = new JArray(new JObject { ["name"] = name, ["amount"] = new JObject { ["value"] = 10 } });

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(products: products), CancellationToken);

            // Assert
            var itemName = ToJObject(SentMessages[0].Content)
                .SelectToken("interactive.action.parameters.order.items[0].name").Value<string>();
            itemName.ShouldBe(new string('A', 59));
            LastRequest.Items[0].Description.ShouldBe(name);
        }

        [Fact]
        public async Task EntryShouldTruncateBodyAndFooterAfterVariableReplacement()
        {
            // Arrange
            SetupCheckoutResult(BuildResult());
            var settings = BuildSettings();
            settings.Message = new string('B', 1100);
            settings.Footer = new string('F', 75);

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            var parameters = ToJObject(SentMessages[0].Content).SelectToken("interactive");
            parameters.SelectToken("body.text").Value<string>().Length.ShouldBe(1024);
            parameters.SelectToken("footer.text").Value<string>().Length.ShouldBe(60);
        }

        [Theory]
        [InlineData("wa.gw.msging.net", "whatsapp")]
        [InlineData("messenger.gw.msging.net", "messenger")]
        [InlineData("instagram.gw.msging.net", "instagram")]
        [InlineData("0mn.io", "blipchat")]
        [InlineData("some.other.domain", "other")]
        public async Task EntryChannelShouldComeFromContactDomain(string domain, string expected)
        {
            // Arrange
            SetContactDomain(domain);
            SetupCheckoutResult(BuildResult(withPix: false));

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(methods: LinkOnlyMethod()), CancellationToken);

            // Assert
            LastRequest.Channel.ShouldBe(expected);
            GetOutput()["status"].Value<string>().ShouldBe("sent");
        }

        [Fact]
        public async Task EntryTunnelWithoutOriginatorShouldUseOtherChannel()
        {
            // Arrange
            SetContactDomain("tunnel.msging.net", new Dictionary<string, string> { { "#tunnel.owner", "owner@msging.net" } });
            SetupCheckoutResult(BuildResult(withPix: false));

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(methods: LinkOnlyMethod()), CancellationToken);

            // Assert
            LastRequest.Channel.ShouldBe("other");
            SentMessages[0].Metadata.ShouldContainKeyAndValue("#tunnel.owner", "owner@msging.net");
            SentMessages[0].Metadata.ContainsKey("#tunnel.originator").ShouldBeFalse();
        }

        [Fact]
        public async Task EntryTunnelShouldCopyTunnelMetadata()
        {
            // Arrange
            var metadata = new Dictionary<string, string>
            {
                { "#tunnel.owner", "owner@msging.net" },
                { "#tunnel.originator", "5511999990000@wa.gw.msging.net" }
            };
            SetContactDomain("tunnel.msging.net", metadata);
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(), CancellationToken);

            // Assert
            LastRequest.Channel.ShouldBe("whatsapp");
            SentMessages[0].Metadata.ShouldContainKeyAndValue("#tunnel.owner", "owner@msging.net");
            SentMessages[0].Metadata.ShouldContainKeyAndValue("#tunnel.originator", "5511999990000@wa.gw.msging.net");
        }

        [Fact]
        public async Task LinkOutsideWhatsAppChannelShouldSendTextLink()
        {
            // Arrange
            SetContactDomain("0mn.io");
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(methods: LinkOnlyMethod()), CancellationToken);

            // Assert
            SentMessages.Count.ShouldBe(1);
            SentMessages[0].Content.ShouldBeOfType<Lime.Messaging.Contents.WebLink>();
            ((Lime.Messaging.Contents.WebLink)SentMessages[0].Content).Uri.ToString().ShouldBe("https://payment.example/checkout");
            GetOutput()["status"].Value<string>().ShouldBe("sent");
        }

        [Fact]
        public async Task PixOutsideWhatsAppChannelShouldBeNotSupported()
        {
            // Arrange
            SetContactDomain("messenger.gw.msging.net");
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(methods: PixOnlyMethod()), CancellationToken);

            // Assert
            await CheckoutExtension.DidNotReceive().CreatePaymentCheckoutAsync(
                Arg.Any<PaymentCheckoutRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>());
            SentMessages.Count.ShouldBe(0);
            GetOutput()["errorCode"].Value<string>().ShouldBe("channel_not_supported");
        }

        [Fact]
        public async Task TwoMethodsOutsideWhatsAppChannelShouldBeNotSupported()
        {
            // Arrange
            SetContactDomain("0mn.io");
            SetupCheckoutResult(BuildResult());

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(), CancellationToken);

            // Assert
            SentMessages.Count.ShouldBe(0);
            GetOutput()["errorCode"].Value<string>().ShouldBe("channel_not_supported");
        }

        [Fact]
        public async Task EntryShouldPassTheCommandTimeoutToTheExtension()
        {
            // Arrange
            CancellationToken commandToken = default;
            CheckoutExtension.CreatePaymentCheckoutAsync(
                    Arg.Any<PaymentCheckoutRequest>(), Arg.Any<IDictionary<string, string>>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    commandToken = ci.ArgAt<CancellationToken>(2);
                    return new Command(EnvelopeId.NewId()) { Status = CommandStatus.Success, Resource = BuildResult() };
                });

            // Act
            await GetTarget().ExecuteAsync(Context, BuildSettings(), CancellationToken);

            // Assert
            commandToken.CanBeCanceled.ShouldBeTrue();
            commandToken.ShouldNotBe(CancellationToken);
        }

        [Fact]
        public void ProductionCommandTimeoutShouldBeTenSeconds()
        {
            GetTarget().CommandTimeout.ShouldBe(TimeSpan.FromSeconds(10));
        }
    }
}
