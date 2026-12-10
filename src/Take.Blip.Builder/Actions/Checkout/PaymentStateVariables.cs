using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Take.Blip.Builder.Actions.Checkout
{
    /// <summary>
    /// Writes and reads the JSON of the Payments action context variables. The context keeps only identifiers and the
    /// last four digits of the saved card; a value that cannot be read is treated as absent.
    /// </summary>
    internal static class PaymentStateVariables
    {
        private const string PURCHASE_ID = "purchaseId";
        private const string CARD_ID = "cardId";
        private const string CARD_LAST_FOUR_DIGITS = "cardLastFourDigits";

        /// <summary>
        /// Serializes the saved card offer waiting for the contact answer.
        /// </summary>
        public static string SerializePending(string purchaseId, string cardId, string cardLastFourDigits)
        {
            return new JObject
            {
                [PURCHASE_ID] = purchaseId,
                [CARD_ID] = cardId,
                [CARD_LAST_FOUR_DIGITS] = cardLastFourDigits
            }.ToString(Formatting.None);
        }

        /// <summary>
        /// Reads the saved card offer; returns <c>false</c> when it is absent or has no purchase or card id.
        /// </summary>
        public static bool TryReadPending(string json, out string purchaseId, out string cardId)
        {
            cardId = null;
            if (!TryReadPurchaseId(json, out purchaseId, out var value))
            {
                return false;
            }

            cardId = ReadString(value, CARD_ID);
            return !string.IsNullOrWhiteSpace(cardId);
        }

        /// <summary>
        /// Serializes the notice of a block waiting after the order, with the purchase id only.
        /// </summary>
        public static string SerializeNotice(string purchaseId)
            => new JObject { [PURCHASE_ID] = purchaseId }.ToString(Formatting.None);

        /// <summary>
        /// Reads the purchase id of the notice; returns <c>false</c> when it is absent.
        /// </summary>
        public static bool TryReadNotice(string json, out string purchaseId)
            => TryReadPurchaseId(json, out purchaseId, out _);

        /// <summary>
        /// Reads the output variable written by a previous execution; returns <c>null</c> when it is absent.
        /// </summary>
        public static JObject ReadOutput(string json) => TryParseObject(json, out var value) ? value : null;

        /// <summary>
        /// Reads a text property of an object written by the action; returns <c>null</c> when it is absent or not text.
        /// </summary>
        public static string ReadString(JObject value, string name)
        {
            var token = value?[name];
            return token != null && token.Type == JTokenType.String ? token.Value<string>() : null;
        }

        private static bool TryReadPurchaseId(string json, out string purchaseId, out JObject value)
        {
            purchaseId = null;
            if (!TryParseObject(json, out value))
            {
                return false;
            }

            purchaseId = ReadString(value, PURCHASE_ID);
            return !string.IsNullOrWhiteSpace(purchaseId);
        }

        private static bool TryParseObject(string json, out JObject value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            try
            {
                using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None })
                {
                    value = JToken.Load(reader) as JObject;
                    return value != null;
                }
            }
            catch (JsonException)
            {
                // A value written by someone else is ignored like an absent one.
                return false;
            }
        }
    }
}
