using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Shouldly;
using Take.Blip.Builder.Actions.Checkout;
using Xunit;

namespace Take.Blip.Builder.UnitTests.Actions.Checkout
{
    public class PaymentProductsReaderTests
    {
        private static List<PaymentProductItem> Read(string json)
        {
            PaymentProductsReader.TryRead(JToken.Parse(json), out var items).ShouldBeTrue();
            return items;
        }

        private static List<PaymentProductItem> ReadVariable(string arrayJson)
        {
            PaymentProductsReader.TryRead(JValue.CreateString(arrayJson), out var items).ShouldBeTrue();
            return items;
        }

        private static void Reject(JToken products)
        {
            PaymentProductsReader.TryRead(products, out var items).ShouldBeFalse();
            items.ShouldBeNull();
        }

        [Theory]
        [InlineData("49.9", 2, 4990L, 9980L)]
        [InlineData("100", 1, 10000L, 10000L)]
        [InlineData("0.125", 1, 13L, 13L)]
        public void LegacyNumericValueShouldConvertToCents(string value, int quantity, long cents, long total)
        {
            // Arrange
            var json = $"[{{\"retailer_id\":\"1\",\"name\":\"T-shirt\",\"amount\":{{\"value\":{value},\"offset\":100}},\"quantity\":{quantity}}}]";

            // Act
            var items = ReadVariable(json);

            // Assert
            items.Count.ShouldBe(1);
            items[0].Amount.ShouldBe(cents);
            items[0].Quantity.ShouldBe(quantity);
            (items[0].Amount * items[0].Quantity).ShouldBe(total);
            items[0].Description.ShouldBe("T-shirt");
            items[0].RetailerId.ShouldBe("1");
        }

        [Fact]
        public void LegacyArrivingOffsetShouldBeIgnored()
        {
            // Act
            var items = ReadVariable("[{\"name\":\"T-shirt\",\"amount\":{\"value\":49.9,\"offset\":1},\"quantity\":1}]");

            // Assert
            items[0].Amount.ShouldBe(4990L);
        }

        [Fact]
        public void LegacyValueAsTextShouldBeReadAsNumber()
        {
            // Act
            var items = ReadVariable("[{\"name\":\"T-shirt\",\"amount\":{\"value\":\"49.9\"},\"quantity\":1}]");

            // Assert
            items[0].Amount.ShouldBe(4990L);
        }

        [Theory]
        [InlineData(" 49.9", 4990L)]
        [InlineData("49.9 ", 4990L)]
        [InlineData("\t49.9\n", 4990L)]
        [InlineData("1e2", 10000L)]
        [InlineData("4.99E1", 4990L)]
        [InlineData(" 1e2 ", 10000L)]
        public void LegacyValueAsTextWithSpacesOrExponentShouldBeReadLikeTheLegacyBlock(string value, long cents)
        {
            // Arrange
            var json = new JArray(new JObject
            {
                ["name"] = "T-shirt",
                ["amount"] = new JObject { ["value"] = value },
                ["quantity"] = 1
            }).ToString();

            // Act
            var items = ReadVariable(json);

            // Assert
            items[0].Amount.ShouldBe(cents);
        }

        [Theory]
        [InlineData("49,9")]
        [InlineData("abc")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("1e")]
        [InlineData("1,000.5")]
        public void LegacyValueAsTextThatIsNotANumberShouldReject(string value)
        {
            // Arrange
            var json = new JArray(new JObject
            {
                ["name"] = "T-shirt",
                ["amount"] = new JObject { ["value"] = value },
                ["quantity"] = 1
            }).ToString();

            // Act + Assert
            Reject(JValue.CreateString(json));
        }

        [Theory]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":49.9}}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":49.9},\"quantity\":null}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":49.9},\"quantity\":0}]")]
        public void LegacyMissingNullOrZeroQuantityShouldBeOne(string json)
        {
            // Act
            var items = ReadVariable(json);

            // Assert
            items[0].Quantity.ShouldBe(1);
            items[0].Amount.ShouldBe(4990L);
        }

        [Theory]
        [InlineData("2", 2)]
        [InlineData("0", 1)]
        public void LegacyTextQuantityShouldBeReadAsNumber(string quantity, int expected)
        {
            // Act
            var items = ReadVariable($"[{{\"name\":\"T-shirt\",\"amount\":{{\"value\":49.9}},\"quantity\":\"{quantity}\"}}]");

            // Assert
            items[0].Quantity.ShouldBe(expected);
        }

        [Theory]
        [InlineData("\"-1\"")]
        [InlineData("\"1.5\"")]
        [InlineData("\"abc\"")]
        public void LegacyInvalidTextQuantityShouldReject(string quantity)
        {
            Reject(JValue.CreateString($"[{{\"name\":\"T-shirt\",\"amount\":{{\"value\":49.9}},\"quantity\":{quantity}}}]"));
        }

        [Fact]
        public void ContractIntegerAmountShouldBeUsedAsIs()
        {
            // Act
            var items = Read("[{\"description\":\"T-shirt\",\"quantity\":2,\"amount\":4990}]");

            // Assert
            items[0].Amount.ShouldBe(4990L);
            items[0].Quantity.ShouldBe(2);
            items[0].Description.ShouldBe("T-shirt");
            items[0].RetailerId.ShouldBe("0");
        }

        [Fact]
        public void MixedFormatsShouldBeDecidedPerItem()
        {
            // Act
            var items = ReadVariable("[{\"name\":\"A\",\"amount\":{\"value\":49.9},\"quantity\":1},{\"description\":\"B\",\"quantity\":1,\"amount\":1000}]");

            // Assert
            items.Count.ShouldBe(2);
            items[0].Amount.ShouldBe(4990L);
            items[1].Amount.ShouldBe(1000L);
        }

        [Theory]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":0},\"quantity\":1}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":-10},\"quantity\":1}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":0.004},\"quantity\":1}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":\"abc\"},\"quantity\":1}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":\"49,9\"},\"quantity\":1}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":null},\"quantity\":1}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"offset\":100},\"quantity\":1}]")]
        [InlineData("[{\"name\":\"\",\"amount\":{\"value\":49.9},\"quantity\":1}]")]
        [InlineData("[{\"amount\":{\"value\":49.9},\"quantity\":1}]")]
        public void LegacyInvalidItemShouldReject(string json)
        {
            Reject(JValue.CreateString(json));
        }

        [Theory]
        [InlineData("[{\"description\":\"T-shirt\",\"quantity\":0,\"amount\":4990}]")]
        [InlineData("[{\"description\":\"T-shirt\",\"quantity\":1,\"amount\":49.9}]")]
        [InlineData("[{\"description\":\"T-shirt\",\"quantity\":1,\"amount\":\"4990\"}]")]
        [InlineData("[{\"quantity\":1,\"amount\":4990}]")]
        [InlineData("[{\"description\":\"T-shirt\",\"amount\":4990}]")]
        public void ContractInvalidItemShouldReject(string json)
        {
            Reject(JToken.Parse(json));
        }

        [Theory]
        [InlineData("[]")]
        [InlineData("\"not-json\"")]
        [InlineData("\"{}\"")]
        public void InvalidProductsShouldReject(string json)
        {
            Reject(JToken.Parse(json));
        }

        [Theory]
        [InlineData("[{\"description\":\"T-shirt\",\"quantity\":1,\"amount\":99999999999999999999999}]")]
        [InlineData("[{\"description\":\"T-shirt\",\"quantity\":3000000000,\"amount\":4990}]")]
        [InlineData("[{\"description\":\"T-shirt\",\"quantity\":2147483647,\"amount\":9223372036854775807}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":1e30}}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":99999999999999999999999}}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":\"99999999999999999999999\"}}]")]
        [InlineData("[{\"name\":\"T-shirt\",\"amount\":{\"value\":49.9},\"quantity\":3000000000}]")]
        public void ValuesThatDoNotFitShouldReject(string json)
        {
            Reject(JValue.CreateString(json));
        }

        [Fact]
        public void LegacyRetailerProductIdShouldWinOverRetailerId()
        {
            // Act
            var items = ReadVariable("[{\"retailer_product_id\":\"sku-9\",\"retailer_id\":\"1\",\"name\":\"T-shirt\",\"amount\":{\"value\":10}}]");

            // Assert
            items[0].RetailerId.ShouldBe("sku-9");
        }

        [Fact]
        public void LegacyMissingRetailerIdShouldUseItemPosition()
        {
            // Act
            var items = ReadVariable("[{\"description\":\"A\",\"quantity\":1,\"amount\":100},{\"name\":\"B\",\"amount\":{\"value\":10},\"retailer_id\":\"\"}]");

            // Assert
            items[1].RetailerId.ShouldBe("1");
        }

        [Fact]
        public void LegacyLiteralListShouldBeAccepted()
        {
            // Act
            var items = Read("[{\"retailer_id\":\"1\",\"name\":\"T-shirt\",\"amount\":{\"value\":49.9,\"offset\":100},\"quantity\":2}]");

            // Assert
            items[0].Amount.ShouldBe(4990L);
            items[0].Quantity.ShouldBe(2);
        }

        [Theory]
        [InlineData("[{\"name\":{\"text\":\"T-shirt\"},\"amount\":{\"value\":49.9},\"quantity\":1}]")]
        [InlineData("[{\"name\":[\"T-shirt\"],\"amount\":{\"value\":49.9},\"quantity\":1}]")]
        [InlineData("[{\"retailer_id\":{\"id\":\"1\"},\"name\":\"T-shirt\",\"amount\":{\"value\":49.9}}]")]
        [InlineData("[{\"retailer_product_id\":[\"1\"],\"name\":\"T-shirt\",\"amount\":{\"value\":49.9}}]")]
        [InlineData("[{\"description\":{\"text\":\"T-shirt\"},\"quantity\":1,\"amount\":4990}]")]
        [InlineData("[{\"description\":[\"T-shirt\"],\"quantity\":1,\"amount\":4990}]")]
        public void TextFieldWithObjectOrArrayShouldReject(string json)
        {
            Reject(JValue.CreateString(json));
            Reject(JToken.Parse(json));
        }

        [Fact]
        public void NonObjectItemShouldReject()
        {
            Reject(JToken.Parse("[1]"));
        }

        [Fact]
        public void NullProductsShouldReject()
        {
            Reject(null);
        }
    }
}
