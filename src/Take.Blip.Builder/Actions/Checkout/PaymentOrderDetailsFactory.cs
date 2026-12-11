using System;
using System.Collections.Generic;
using Lime.Protocol;
using Take.Blip.Builder.Actions.Checkout.Settings;
using Takenet.Iris.Messaging.Payment;

namespace Take.Blip.Builder.Actions.Checkout
{
    /// <summary>
    /// Builds the Meta (WhatsApp) order details interactive message for the Checkout and the own provider.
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
        /// <param name="referenceId">The order number shown to the contact.</param>
        /// <param name="paymentSettings">One payment setting per configured method, in order.</param>
        /// <param name="items">The normalized product items.</param>
        public static Document Create(
            CheckoutSettings settings,
            string orderType,
            string referenceId,
            IReadOnlyList<JsonDocument> paymentSettings,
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

            var paymentSettingDocuments = new object[paymentSettings.Count];
            for (var i = 0; i < paymentSettings.Count; i++)
            {
                paymentSettingDocuments[i] = paymentSettings[i];
            }

            var parameters = new JsonDocument
            {
                ["reference_id"] = referenceId,
                ["type"] = orderType,
                ["payment_type"] = "br",
                ["payment_settings"] = paymentSettingDocuments,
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

        /// <summary>
        /// Creates the payment settings of a Checkout order from the checkout result.
        /// </summary>
        /// <param name="requestMethods">The payment method identifiers, in order (<c>payment_link</c>, <c>pix</c>).</param>
        /// <param name="result">The checkout result returned by the payment application.</param>
        public static JsonDocument[] CreateCheckoutPaymentSettings(IReadOnlyList<string> requestMethods, PaymentCheckoutResult result)
        {
            var paymentSettings = new JsonDocument[requestMethods.Count];
            for (var i = 0; i < requestMethods.Count; i++)
            {
                paymentSettings[i] = string.Equals(requestMethods[i], PaymentCheckoutRequest.PAYMENT_METHOD_PAYMENT_LINK, StringComparison.Ordinal)
                    ? CreateLinkSetting(result.PaymentLink)
                    : CreatePixSetting(result.Pix.Code, result.Pix.MerchantName, result.Pix.Key, PIX_KEY_TYPE_CNPJ);
            }

            return paymentSettings;
        }

        /// <summary>
        /// Creates the payment settings of an own provider order from the validated block methods: the link as typed,
        /// the Pix with <c>key_type</c> mapped from the key type, and the bank slip with digits only.
        /// </summary>
        /// <param name="methods">The validated own provider methods, in order.</param>
        public static JsonDocument[] CreateOwnProviderPaymentSettings(IReadOnlyList<PaymentMethodSettings> methods)
        {
            var paymentSettings = new JsonDocument[methods.Count];
            for (var i = 0; i < methods.Count; i++)
            {
                var method = methods[i];
                switch (method.PaymentMethod)
                {
                    case CheckoutSettings.PAYMENT_METHOD_LINK:
                        paymentSettings[i] = CreateLinkSetting(method.PaymentLink.Trim());
                        break;
                    case CheckoutSettings.PAYMENT_METHOD_PIX:
                        paymentSettings[i] = CreatePixSetting(
                            method.PixCode.Trim(),
                            method.BusinessName.Trim(),
                            method.PixKey.Trim(),
                            OwnProviderRules.MapPixKeyType(method.PixKeyType));
                        break;
                    default:
                        paymentSettings[i] = CreateBankSlipSetting(OwnProviderRules.DigitsOnly(method.BankSlipCode));
                        break;
                }
            }

            return paymentSettings;
        }

        private static JsonDocument CreateLinkSetting(string uri)
        {
            return new JsonDocument
            {
                ["type"] = "payment_link",
                ["payment_link"] = new JsonDocument { ["uri"] = uri }
            };
        }

        private static JsonDocument CreatePixSetting(string code, string merchantName, string key, string keyType)
        {
            return new JsonDocument
            {
                ["type"] = "pix_dynamic_code",
                ["pix_dynamic_code"] = new JsonDocument
                {
                    ["code"] = code,
                    ["merchant_name"] = merchantName,
                    ["key"] = key,
                    ["key_type"] = keyType
                }
            };
        }

        private static JsonDocument CreateBankSlipSetting(string digitableLine)
        {
            return new JsonDocument
            {
                ["type"] = "boleto",
                ["boleto"] = new JsonDocument { ["digitable_line"] = digitableLine }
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
