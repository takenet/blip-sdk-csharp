using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Take.Blip.Builder.Actions.Checkout
{
    /// <summary>
    /// Reads the products setting of the Payments action, accepting both the contract format (<c>amount</c> integer,
    /// in cents) and the legacy block format (<c>amount</c> object with <c>value</c> in reais), deciding item by item
    /// by its structure. A product that cannot be read makes the whole read fail, so the action returns an error.
    /// </summary>
    internal static class PaymentProductsReader
    {
        private const int MONEY_OFFSET = 100;
        private const NumberStyles DECIMAL_STYLES = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        private const NumberStyles INTEGER_STYLES = NumberStyles.AllowLeadingSign;

        /// <summary>
        /// Tries to read the products into a normalized list.
        /// </summary>
        public static bool TryRead(JToken products, out List<PaymentProductItem> items)
        {
            items = null;
            var array = ResolveArray(products);
            if (array == null || array.Count == 0)
            {
                return false;
            }

            var result = new List<PaymentProductItem>(array.Count);
            for (var index = 0; index < array.Count; index++)
            {
                if (!(array[index] is JObject itemObject) || !TryReadItem(itemObject, index, out var item))
                {
                    return false;
                }

                result.Add(item);
            }

            items = result;
            return true;
        }

        private static JArray ResolveArray(JToken products)
        {
            if (products == null)
            {
                return null;
            }

            if (products.Type == JTokenType.Array)
            {
                return (JArray)products;
            }

            if (products.Type != JTokenType.String)
            {
                return null;
            }

            var text = products.Value<string>();
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            try
            {
                using (var reader = new JsonTextReader(new StringReader(text)) { FloatParseHandling = FloatParseHandling.Decimal })
                {
                    var token = JToken.Load(reader);
                    return token.Type == JTokenType.Array ? (JArray)token : null;
                }
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static bool TryReadItem(JObject itemObject, int index, out PaymentProductItem item)
        {
            item = null;
            var amountToken = itemObject["amount"];
            if (amountToken == null || amountToken.Type == JTokenType.Null)
            {
                return false;
            }

            if (amountToken.Type == JTokenType.Object)
            {
                return TryReadLegacyItem(itemObject, (JObject)amountToken, index, out item);
            }

            if (amountToken.Type == JTokenType.Integer)
            {
                return TryReadContractItem(itemObject, amountToken, index, out item);
            }

            return false;
        }

        private static bool TryReadContractItem(JObject itemObject, JToken amountToken, int index, out PaymentProductItem item)
        {
            item = null;
            var amount = amountToken.Value<long>();
            if (amount <= 0)
            {
                return false;
            }

            var description = itemObject.Value<string>("description");
            if (string.IsNullOrWhiteSpace(description))
            {
                return false;
            }

            var quantityToken = itemObject["quantity"];
            if (quantityToken == null || quantityToken.Type != JTokenType.Integer)
            {
                return false;
            }

            var quantity = quantityToken.Value<long>();
            if (quantity < 1)
            {
                return false;
            }

            item = new PaymentProductItem(description, (int)quantity, amount, index.ToString(CultureInfo.InvariantCulture));
            return true;
        }

        private static bool TryReadLegacyItem(JObject itemObject, JObject amountObject, int index, out PaymentProductItem item)
        {
            item = null;
            if (!TryReadLegacyValue(amountObject["value"], out var value) || value <= 0m)
            {
                return false;
            }

            var amount = (long)Math.Round(value * MONEY_OFFSET, MidpointRounding.AwayFromZero);
            if (amount <= 0)
            {
                return false;
            }

            var name = itemObject.Value<string>("name");
            if (string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            if (!TryReadLegacyQuantity(itemObject["quantity"], out var quantity))
            {
                return false;
            }

            item = new PaymentProductItem(name, quantity, amount, ResolveLegacyRetailerId(itemObject, index));
            return true;
        }

        private static bool TryReadLegacyValue(JToken valueToken, out decimal value)
        {
            value = 0m;
            if (valueToken == null)
            {
                return false;
            }

            switch (valueToken.Type)
            {
                case JTokenType.Integer:
                case JTokenType.Float:
                    value = valueToken.Value<decimal>();
                    return true;
                case JTokenType.String:
                    return decimal.TryParse(valueToken.Value<string>(), DECIMAL_STYLES, CultureInfo.InvariantCulture, out value);
                default:
                    return false;
            }
        }

        private static bool TryReadLegacyQuantity(JToken quantityToken, out int quantity)
        {
            quantity = 1;
            if (quantityToken == null || quantityToken.Type == JTokenType.Null)
            {
                return true;
            }

            long raw;
            switch (quantityToken.Type)
            {
                case JTokenType.Integer:
                    raw = quantityToken.Value<long>();
                    break;
                case JTokenType.String:
                    if (!long.TryParse(quantityToken.Value<string>(), INTEGER_STYLES, CultureInfo.InvariantCulture, out raw))
                    {
                        return false;
                    }

                    break;
                default:
                    return false;
            }

            if (raw < 0)
            {
                return false;
            }

            quantity = raw == 0 ? 1 : (int)raw;
            return true;
        }

        private static string ResolveLegacyRetailerId(JObject itemObject, int index)
        {
            var retailer = itemObject.Value<string>("retailer_product_id");
            if (string.IsNullOrWhiteSpace(retailer))
            {
                retailer = itemObject.Value<string>("retailer_id");
            }

            return string.IsNullOrWhiteSpace(retailer) ? index.ToString(CultureInfo.InvariantCulture) : retailer;
        }
    }
}
