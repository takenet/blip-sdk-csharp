using System;
using System.Collections.Generic;
using Lime.Protocol;
using Take.Blip.Builder.Actions.Checkout.Settings;
using Takenet.Iris.Messaging.Payment;

namespace Take.Blip.Builder.Actions.Checkout
{
    /// <summary>
    /// Builds the Meta (WhatsApp) order details interactive message for the Checkout provider.
    /// </summary>
    internal static class PaymentOrderDetailsFactory
    {
        private const int MONEY_OFFSET = 100;
        private const int MAX_ITEM_NAME_LENGTH = 60;
        private const int MAX_BODY_LENGTH = 1024;
        private const int MAX_FOOTER_LENGTH = 60;
        private const string PIX_KEY_TYPE_CNPJ = "CNPJ";

        /// <summary>
        /// Creates the order details document.
        /// </summary>
        /// <param name="settings">The action settings.</param>
        /// <param name="orderType">The resolved order type (for example <c>digital-goods</c>).</param>
        /// <param name="requestMethods">The payment method identifiers, in order (<c>payment_link</c>, <c>pix</c>).</param>
        /// <param name="result">The checkout result returned by the payment application.</param>
        /// <param name="items">The normalized product items.</param>
        public static Document Create(
            CheckoutSettings settings,
            string orderType,
            IReadOnlyList<string> requestMethods,
            PaymentCheckoutResult result,
            IReadOnlyList<PaymentProductItem> items)
        {
            long subtotal = 0;
            var itemDocuments = new object[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                subtotal += item.Amount * item.Quantity;
                itemDocuments[i] = new JsonDocument
                {
                    ["retailer_id"] = item.RetailerId,
                    ["name"] = TextLimiter.Truncate(item.Description, MAX_ITEM_NAME_LENGTH),
                    ["amount"] = CreateMoney(item.Amount),
                    ["quantity"] = item.Quantity
                };
            }

            var paymentSettings = new object[requestMethods.Count];
            for (var i = 0; i < requestMethods.Count; i++)
            {
                paymentSettings[i] = CreatePaymentSetting(requestMethods[i], result);
            }

            var parameters = new JsonDocument
            {
                ["reference_id"] = result.ReferenceId,
                ["type"] = orderType,
                ["payment_type"] = "br",
                ["payment_settings"] = paymentSettings,
                ["currency"] = settings.Currency,
                ["total_amount"] = CreateMoney(subtotal),
                ["order"] = new JsonDocument
                {
                    ["status"] = "pending",
                    ["tax"] = CreateMoney(0),
                    ["items"] = itemDocuments,
                    ["subtotal"] = CreateMoney(subtotal)
                }
            };

            var interactive = new JsonDocument
            {
                ["type"] = "order_details",
                ["body"] = new JsonDocument { ["text"] = TextLimiter.Truncate(settings.Message, MAX_BODY_LENGTH) },
                ["action"] = new JsonDocument
                {
                    ["name"] = "review_and_pay",
                    ["parameters"] = parameters
                }
            };

            if (!string.IsNullOrWhiteSpace(settings.Header))
            {
                interactive["header"] = new JsonDocument { ["type"] = "text", ["text"] = settings.Header };
            }

            if (!string.IsNullOrWhiteSpace(settings.Footer))
            {
                interactive["footer"] = new JsonDocument { ["text"] = TextLimiter.Truncate(settings.Footer, MAX_FOOTER_LENGTH) };
            }

            return new JsonDocument
            {
                ["recipient_type"] = "individual",
                ["type"] = "interactive",
                ["interactive"] = interactive
            };
        }

        private static JsonDocument CreatePaymentSetting(string requestMethod, PaymentCheckoutResult result)
        {
            if (string.Equals(requestMethod, PaymentCheckoutRequest.PAYMENT_METHOD_PAYMENT_LINK, StringComparison.Ordinal))
            {
                return new JsonDocument
                {
                    ["type"] = "payment_link",
                    ["payment_link"] = new JsonDocument { ["uri"] = result.PaymentLink }
                };
            }

            var pix = result.Pix;
            return new JsonDocument
            {
                ["type"] = "pix_dynamic_code",
                ["pix_dynamic_code"] = new JsonDocument
                {
                    ["code"] = pix.Code,
                    ["merchant_name"] = pix.MerchantName,
                    ["key"] = pix.Key,
                    ["key_type"] = PIX_KEY_TYPE_CNPJ
                }
            };
        }

        private static JsonDocument CreateMoney(long value)
        {
            return new JsonDocument
            {
                ["value"] = value,
                ["offset"] = MONEY_OFFSET
            };
        }
    }
}
