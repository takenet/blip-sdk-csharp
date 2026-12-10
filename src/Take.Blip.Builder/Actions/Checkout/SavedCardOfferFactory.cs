using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Lime.Protocol;

namespace Take.Blip.Builder.Actions.Checkout
{
    /// <summary>
    /// Builds the WhatsApp saved card offer: the order summary and two reply buttons with fixed ids, one that pays with the
    /// saved card and one that sends the order with the other payment methods. The texts are product-approved constants.
    /// </summary>
    internal static class SavedCardOfferFactory
    {
        private const int MONEY_OFFSET = 100;
        private const int MAX_BODY_LENGTH = 1024;
        private const string SUMMARY_TITLE = "\U0001F6D2 Resumo do seu pedido";
        private const string SEPARATOR = "-------------------------------";
        private const string TOTAL_PREFIX = "*Valor total: R$ ";
        private const string QUESTION = "Como deseja pagar?";
        private const string SAVED_CARD_TITLE_PREFIX = "Cartão final ";
        private const string OTHER_METHOD_TITLE = "Outra forma";
        private const char LINE_BREAK = '\n';

        private static readonly NumberFormatInfo MoneyFormat = NumberFormatInfo.ReadOnly(new NumberFormatInfo
        {
            NumberGroupSeparator = ".",
            NumberDecimalSeparator = ",",
            NumberGroupSizes = new[] { 3 }
        });

        /// <summary>
        /// Creates the offer document.
        /// </summary>
        /// <param name="items">The normalized product items, with amounts in cents.</param>
        /// <param name="cardId">The saved card identifier, used in the pay button id.</param>
        /// <param name="lastFourDigits">The last four digits of the saved card, shown in the pay button title.</param>
        public static Document Create(IReadOnlyList<PaymentProductItem> items, string cardId, string lastFourDigits)
        {
            return new JsonDocument
            {
                ["type"] = "interactive",
                ["interactive"] = new JsonDocument
                {
                    ["type"] = "button",
                    ["body"] = new JsonDocument { ["text"] = TextLimiter.Truncate(BuildBody(items), MAX_BODY_LENGTH) },
                    ["action"] = new JsonDocument
                    {
                        ["buttons"] = new object[]
                        {
                            CreateButton(CheckoutConstants.PAY_ONE_CLICK_BUTTON_PREFIX + cardId, SAVED_CARD_TITLE_PREFIX + lastFourDigits),
                            CreateButton(CheckoutConstants.ACCESS_PAYMENT_LINK_BUTTON, OTHER_METHOD_TITLE)
                        }
                    }
                }
            };
        }

        /// <summary>
        /// Formats an amount in cents as Brazilian reais, for example <c>123456</c> as <c>1.234,56</c>.
        /// </summary>
        public static string FormatMoney(long cents)
        {
            var builder = new StringBuilder(16);
            AppendMoney(builder, cents);
            return builder.ToString();
        }

        private static string BuildBody(IReadOnlyList<PaymentProductItem> items)
        {
            var builder = new StringBuilder(128 * (items.Count + 1));
            builder.Append(SUMMARY_TITLE).Append(LINE_BREAK).Append(LINE_BREAK);

            long total = 0;
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var subtotal = item.Amount * item.Quantity;
                total += subtotal;

                builder.Append('*').Append(item.Description).Append('*').Append(LINE_BREAK);
                builder.Append(item.Quantity.ToString(CultureInfo.InvariantCulture)).Append(" x R$ ");
                AppendMoney(builder, item.Amount);
                builder.Append(" = R$ ");
                AppendMoney(builder, subtotal);
                builder.Append(LINE_BREAK).Append(LINE_BREAK);
            }

            builder.Append(SEPARATOR).Append(LINE_BREAK);
            builder.Append(TOTAL_PREFIX);
            AppendMoney(builder, total);
            builder.Append('*').Append(LINE_BREAK);
            builder.Append(SEPARATOR).Append(LINE_BREAK).Append(LINE_BREAK);
            builder.Append(QUESTION).Append(LINE_BREAK).Append(LINE_BREAK);
            return builder.ToString();
        }

        private static void AppendMoney(StringBuilder builder, long cents)
        {
            builder.Append((cents / MONEY_OFFSET).ToString("#,0", MoneyFormat));
            builder.Append(',');
            builder.Append((cents % MONEY_OFFSET).ToString("00", CultureInfo.InvariantCulture));
        }

        private static JsonDocument CreateButton(string id, string title)
        {
            return new JsonDocument
            {
                ["type"] = "reply",
                ["reply"] = new JsonDocument
                {
                    ["id"] = id,
                    ["title"] = title
                }
            };
        }
    }
}
