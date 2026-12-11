using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Lime.Protocol;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Shouldly;
using Take.Blip.Builder.Actions.Checkout.Settings;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentsActionOwnProviderTests : PaymentsActionTestsBase
    {
        [Fact]
        public async Task OwnProviderShouldSendTheOrderWithoutAnyCommand()
        {
            // Act
            await GetTarget().ExecuteAsync(Context, BuildOwnSettings(new[] { OwnPix(), OwnLink() }), CancellationToken);

            // Assert
            await AssertNoPaymentCommandSentAsync();
            SentMessages.Count.ShouldBe(1);
            var parameters = GetParameters();
            parameters["reference_id"].Value<string>().ShouldBe("A-77");
            parameters["type"].Value<string>().ShouldBe("physical-goods");
            var paymentSettings = (JArray)parameters["payment_settings"];
            paymentSettings.Count.ShouldBe(2);
            paymentSettings[0]["type"].Value<string>().ShouldBe("pix_dynamic_code");
            paymentSettings[0].SelectToken("pix_dynamic_code.code").Value<string>().ShouldBe("00020126580014br.gov.bcb.pix0136synthetic");
            paymentSettings[0].SelectToken("pix_dynamic_code.merchant_name").Value<string>().ShouldBe("Store A");
            paymentSettings[0].SelectToken("pix_dynamic_code.key").Value<string>().ShouldBe("store@example.com");
            paymentSettings[0].SelectToken("pix_dynamic_code.key_type").Value<string>().ShouldBe("EMAIL");
            paymentSettings[1].SelectToken("payment_link.uri").Value<string>().ShouldBe("https://store.example/pay/123");

            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("sent");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            output["checkoutId"].Type.ShouldBe(JTokenType.Null);
            output["referenceId"].Value<string>().ShouldBe("A-77");
            output["errorCode"].Type.ShouldBe(JTokenType.Null);
            SetVariables.ShouldNotContainKey("paymentKey");
            SetVariables.ShouldNotContainKey("paymentNotice");
            DeletedVariables.ShouldContain("paymentKey");
        }

        [Theory]
        [InlineData("A-77")]
        [InlineData("pedido_12.3")]
        [InlineData("12345678901234567890123456789012345")]
        public async Task ReferenceIdShouldBeUsedAsIs(string referenceId)
        {
            // Act
            await GetTarget().ExecuteAsync(Context, BuildOwnSettings(referenceId: referenceId), CancellationToken);

            // Assert
            GetParameters()["reference_id"].Value<string>().ShouldBe(referenceId);
            GetOutput()["referenceId"].Value<string>().ShouldBe(referenceId);
        }

        [Fact]
        public async Task ReferenceIdFromTheFlowVariableShouldBeUsed()
        {
            // Arrange
            var settings = JObject.FromObject(BuildOwnSettings(referenceId: "{{orderNumber}}"));
            settings["referenceId"] = "A-77";

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            GetParameters()["reference_id"].Value<string>().ShouldBe("A-77");
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public async Task EmptyReferenceIdShouldBeRefFollowedByUnixMilliseconds(string referenceId)
        {
            // Arrange
            var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            // Act
            await GetTarget().ExecuteAsync(Context, BuildOwnSettings(referenceId: referenceId), CancellationToken);

            // Assert
            var after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var reference = GetParameters()["reference_id"].Value<string>();
            reference.ShouldStartWith("REF");
            var milliseconds = long.Parse(reference.Substring(3), CultureInfo.InvariantCulture);
            milliseconds.ShouldBeInRange(before, after);
            GetOutput()["referenceId"].Value<string>().ShouldBe(reference);
        }

        [Theory]
        [InlineData("cpf", "529.982.247-25", "CPF")]
        [InlineData("cnpj", "11.222.333/0001-81", "CNPJ")]
        [InlineData("email", "store@example.com", "EMAIL")]
        [InlineData("phone", "+5511999990000", "PHONE")]
        [InlineData("random", "123e4567-e89b-12d3-a456-426614174000", "EVP")]
        public async Task PixKeyTypeShouldBeMappedForMeta(string keyType, string key, string expected)
        {
            // Act
            await GetTarget().ExecuteAsync(Context, BuildOwnSettings(new[] { OwnPix(keyType, key) }), CancellationToken);

            // Assert
            var pix = GetParameters().SelectToken("payment_settings[0].pix_dynamic_code");
            pix["key_type"].Value<string>().ShouldBe(expected);
            pix["key"].Value<string>().ShouldBe(key);
            pix["merchant_name"].Value<string>().ShouldBe("Store A");
            pix.ToString().ShouldNotContain("RANDOM_KEY");
        }

        [Fact]
        public async Task PixValuesShouldBeTrimmed()
        {
            // Act
            await GetTarget().ExecuteAsync(Context, BuildOwnSettings(new[] { OwnPix("email", " store@example.com ", " Store A ", " 000201 ") }), CancellationToken);

            // Assert
            var pix = GetParameters().SelectToken("payment_settings[0].pix_dynamic_code");
            pix["key"].Value<string>().ShouldBe("store@example.com");
            pix["merchant_name"].Value<string>().ShouldBe("Store A");
            pix["code"].Value<string>().ShouldBe("000201");
        }

        [Theory]
        [InlineData("23793.38128 60000.000003 00000.000400 1 84340000012345", "23793381286000000000300000000400184340000012345")]
        [InlineData("836200000005 667800481000 180975657313 001589636081", "836200000005667800481000180975657313001589636081")]
        public async Task BankSlipShouldBeSentWithDigitsOnly(string code, string expected)
        {
            // Act
            await GetTarget().ExecuteAsync(Context, BuildOwnSettings(new[] { OwnBankSlip(code) }), CancellationToken);

            // Assert
            var setting = GetParameters().SelectToken("payment_settings[0]");
            setting["type"].Value<string>().ShouldBe("boleto");
            setting.SelectToken("boleto.digitable_line").Value<string>().ShouldBe(expected);
        }

        [Fact]
        public async Task ItemNameShouldBeTruncatedAt60AndKeepTheRetailerId()
        {
            // Arrange
            var name = new string('n', 70);
            var products = JValue.CreateString("[{\"retailer_id\":\"sku-9\",\"name\":\"" + name + "\",\"amount\":{\"value\":49.9,\"offset\":100},\"quantity\":2},{\"name\":\"Cap\",\"amount\":{\"value\":10,\"offset\":100}}]");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildOwnSettings(products: products), CancellationToken);

            // Assert
            var items = (JArray)GetParameters().SelectToken("order.items");
            items[0]["name"].Value<string>().ShouldBe(new string('n', 60));
            items[0]["retailer_id"].Value<string>().ShouldBe("sku-9");
            items[0].SelectToken("amount.value").Value<long>().ShouldBe(4990);
            items[0]["quantity"].Value<int>().ShouldBe(2);
            items[1]["retailer_id"].Value<string>().ShouldBe("1");
            GetParameters().SelectToken("total_amount.value").Value<long>().ShouldBe(10980);
        }

        [Fact]
        public async Task MessageAndFooterShouldBeTruncatedAtTheMetaLimits()
        {
            // Arrange
            var settings = BuildOwnSettings();
            settings.Message = new string('m', 1023) + "\U0001F600";
            settings.Footer = new string('f', 70);

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            var interactive = SerializeDocument(SentMessages[0].Content)["interactive"];
            interactive.SelectToken("body.text").Value<string>().ShouldBe(new string('m', 1023));
            interactive.SelectToken("footer.text").Value<string>().ShouldBe(new string('f', 60));
        }

        [Fact]
        public async Task LinkOutsideWhatsAppShouldBeSentAsTextLink()
        {
            // Arrange
            SetContactDomain("0mn.io");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildOwnSettings(new[] { OwnLink(" https://store.example/pay/123 ") }), CancellationToken);

            // Assert
            await AssertNoPaymentCommandSentAsync();
            var link = SentMessages[0].Content.ShouldBeOfType<Lime.Messaging.Contents.WebLink>();
            link.Uri.ToString().ShouldBe("https://store.example/pay/123");
            link.Text.ShouldBe("Your order details:");
            GetOutput()["status"].Value<string>().ShouldBe("sent");
        }

        public static IEnumerable<object[]> MethodsNotSupportedOutsideWhatsApp()
        {
            yield return new object[] { new[] { OwnPix() } };
            yield return new object[] { new[] { OwnBankSlip() } };
            yield return new object[] { new[] { OwnLink(), OwnPix() } };
        }

        [Theory]
        [MemberData(nameof(MethodsNotSupportedOutsideWhatsApp))]
        public async Task PixBankSlipOrTwoMethodsOutsideWhatsAppShouldBeChannelNotSupported(PaymentMethodSettings[] methods)
        {
            // Arrange
            SetContactDomain("messenger.gw.msging.net");

            // Act
            await GetTarget().ExecuteAsync(Context, BuildOwnSettings(methods), CancellationToken);

            // Assert
            SentMessages.Count.ShouldBe(0);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("error");
            output["errorCode"].Value<string>().ShouldBe("channel_not_supported");
        }

        [Fact]
        public async Task TunnelMetadataShouldBeCopied()
        {
            // Arrange
            SetContactDomain("tunnel.msging.net", new Dictionary<string, string>
            {
                { "#tunnel.owner", "owner@msging.net" },
                { "#tunnel.originator", "5511999990000@wa.gw.msging.net" },
                { "other", "value" }
            });

            // Act
            await GetTarget().ExecuteAsync(Context, BuildOwnSettings(), CancellationToken);

            // Assert
            var metadata = SentMessages[0].Metadata;
            metadata["#tunnel.owner"].ShouldBe("owner@msging.net");
            metadata["#tunnel.originator"].ShouldBe("5511999990000@wa.gw.msging.net");
            metadata.ShouldNotContainKey("other");
            GetParameters()["reference_id"].Value<string>().ShouldBe("A-77");
        }

        [Theory]
        [InlineData("\"in_block\"")]
        [InlineData("\"always\"")]
        [InlineData("1")]
        public async Task OwnProvider_IgnoresNotificationScope(string scopeJson)
        {
            // Arrange
            var settings = BuildOwnSettings();
            settings.NotificationScope = JToken.Parse(scopeJson);

            // Act
            await GetTarget().ExecuteAsync(Context, settings, CancellationToken);

            // Assert
            await AssertNoPaymentCommandSentAsync();
            SentMessages.Count.ShouldBe(1);
            var output = GetOutput();
            output["status"].Value<string>().ShouldBe("sent");
            output["awaitInput"].Value<bool>().ShouldBeFalse();
            SetVariables.ShouldNotContainKey("paymentNotice");
        }

        [Fact]
        public async Task OrderDeliveryFailureShouldBecomeErrorWithoutException()
        {
            // Arrange
            Sender.SendMessageAsync(Arg.Any<Message>(), Arg.Any<CancellationToken>()).Returns<Task>(_ => throw new InvalidOperationException("send"));

            // Act
            var exception = await Record.ExceptionAsync(() => GetTarget().ExecuteAsync(Context, BuildOwnSettings(), CancellationToken));

            // Assert
            exception.ShouldBeNull();
            GetOutput()["status"].Value<string>().ShouldBe("error");
        }

        private JObject GetParameters()
        {
            return (JObject)SerializeDocument(SentMessages[0].Content).SelectToken("interactive.action.parameters");
        }
    }
}
