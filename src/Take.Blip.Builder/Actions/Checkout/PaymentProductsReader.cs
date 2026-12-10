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

            try
            {
                var result = new List<PaymentProductItem>(array.Count);
                long total = 0;
                for (var index = 0; index < array.Count; index++)
                {
                    if (!(array[index] is JObject itemObject) || !TryReadItem(itemObject, index, out var item))
                    {
                        return false;
                    }

                    total = checked(total + checked(item.Amount * item.Quantity));
                    result.Add(item);
                }

                items = result;
                return true;
            }
            catch (OverflowException)
            {
                // Values that do not fit the order total are rejected like any other invalid item.
                return false;
            }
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
            if (!TryGetInt64(amountToken, out var amount) || amount <= 0)
            {
                return false;
            }

            if (!TryReadText(itemObject, "description", out var description) || string.IsNullOrWhiteSpace(description))
            {
                return false;
            }

            if (!TryGetInt64(itemObject["quantity"], out var quantity) || quantity < 1)
            {
                return false;
            }

            item = new PaymentProductItem(description, checked((int)quantity), amount, index.ToString(CultureInfo.InvariantCulture));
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

            if (!TryReadText(itemObject, "name", out var name) || string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            if (!TryReadLegacyQuantity(itemObject["quantity"], out var quantity)
                || !TryResolveLegacyRetailerId(itemObject, index, out var retailerId))
            {
                return false;
            }

            item = new PaymentProductItem(name, quantity, amount, retailerId);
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
                    if (!TryGetInt64(valueToken, out var integer))
                    {
                        return false;
                    }

                    value = integer;
                    return true;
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
                    if (!TryGetInt64(quantityToken, out raw))
                    {
                        return false;
                    }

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

            quantity = raw == 0 ? 1 : checked((int)raw);
            return true;
        }

        private static bool TryGetInt64(JToken token, out long value)
        {
            if (token is JValue jValue && token.Type == JTokenType.Integer && jValue.Value is long integer)
            {
                value = integer;
                return true;
            }

            value = 0;
            return false;
        }

        private static bool TryResolveLegacyRetailerId(JObject itemObject, int index, out string retailerId)
        {
            retailerId = null;
            if (!TryReadText(itemObject, "retailer_product_id", out var retailer))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(retailer) && !TryReadText(itemObject, "retailer_id", out retailer))
            {
                return false;
            }

            retailerId = string.IsNullOrWhiteSpace(retailer) ? index.ToString(CultureInfo.InvariantCulture) : retailer;
            return true;
        }

        private static bool TryReadText(JObject itemObject, string propertyName, out string text)
        {
            text = null;
            var token = itemObject[propertyName];
            if (token == null)
            {
                return true;
            }

            if (!(token is JValue value))
            {
                return false;
            }

            text = value.Value<string>();
            return true;
        }
    }
}
