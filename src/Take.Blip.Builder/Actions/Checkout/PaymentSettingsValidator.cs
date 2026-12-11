using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Take.Blip.Builder.Actions.Checkout.Settings;
using Takenet.Iris.Messaging.Payment;

namespace Take.Blip.Builder.Actions.Checkout
{
    /// <summary>
    /// Validates the Payments action settings before any command, for the Checkout and the own provider. An invalid
    /// configuration becomes the <c>invalid_settings</c> error output; nothing here throws.
    /// </summary>
    internal static class PaymentSettingsValidator
    {
        /// <summary>
        /// Validates the settings and returns the payment methods and the normalized product items.
        /// </summary>
        public static bool TryValidate(CheckoutSettings settings, out PaymentMethodSettings[] methods, out List<PaymentProductItem> items)
        {
            methods = null;
            items = null;

            if (!string.Equals(settings.Currency, CheckoutSettings.CURRENCY_BRL, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(settings.Message)
                || !IsTypeValid(settings.Type)
                || !IsProviderBlockValid(settings))
            {
                return false;
            }

            return TryValidateMethods(settings.Provider, settings.PaymentMethods, out methods)
                   && PaymentProductsReader.TryRead(settings.Products, out items);
        }

        /// <summary>
        /// Whether the block uses the own provider.
        /// </summary>
        public static bool IsOwnProvider(CheckoutSettings settings)
            => string.Equals(settings.Provider, CheckoutSettings.PROVIDER_OWN, StringComparison.Ordinal);

        /// <summary>
        /// Whether the block uses the Checkout provider with <c>notificationScope</c> equal to <c>in_block</c>. Any other
        /// value, including an unknown one, behaves like the default <c>until_24h</c>; the own provider ignores the field.
        /// </summary>
        public static bool IsCheckoutInBlock(CheckoutSettings settings)
        {
            var scope = settings.NotificationScope;
            return string.Equals(settings.Provider, CheckoutSettings.PROVIDER_CHECKOUT, StringComparison.Ordinal)
                   && scope != null
                   && scope.Type == JTokenType.String
                   && string.Equals(scope.Value<string>(), CheckoutSettings.NOTIFICATION_SCOPE_IN_BLOCK, StringComparison.Ordinal);
        }

        private static bool IsProviderBlockValid(CheckoutSettings settings)
        {
            if (string.Equals(settings.Provider, CheckoutSettings.PROVIDER_CHECKOUT, StringComparison.Ordinal))
            {
                return !string.IsNullOrWhiteSpace(settings.Merchant) && IsNotificationScopeValid(settings.NotificationScope);
            }

            if (IsOwnProvider(settings))
            {
                return string.IsNullOrWhiteSpace(settings.Merchant) && OwnProviderRules.IsReferenceIdValid(settings.ReferenceId);
            }

            return false;
        }

        private static bool TryValidateMethods(string blockProvider, PaymentMethodSettings[] methods, out PaymentMethodSettings[] validated)
        {
            validated = null;
            if (methods == null || methods.Length < 1 || methods.Length > 2)
            {
                return false;
            }

            var isOwnProvider = string.Equals(blockProvider, CheckoutSettings.PROVIDER_OWN, StringComparison.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < methods.Length; i++)
            {
                var method = methods[i];
                if (method == null
                    || (method.Provider != null && !string.Equals(method.Provider, blockProvider, StringComparison.Ordinal))
                    || method.PaymentMethod == null
                    || !seen.Add(method.PaymentMethod)
                    || !(isOwnProvider ? IsOwnMethodValid(method) : IsCheckoutMethodValid(method)))
                {
                    return false;
                }
            }

            validated = methods;
            return true;
        }

        private static bool IsCheckoutMethodValid(PaymentMethodSettings method)
            => (string.Equals(method.PaymentMethod, CheckoutSettings.PAYMENT_METHOD_LINK, StringComparison.Ordinal)
                || string.Equals(method.PaymentMethod, CheckoutSettings.PAYMENT_METHOD_PIX, StringComparison.Ordinal))
               && IsStatusMessagesValid(method.PaymentMethod, method.StatusMessages);

        private static bool IsOwnMethodValid(PaymentMethodSettings method)
        {
            if (method.StatusMessages != null)
            {
                return false;
            }

            switch (method.PaymentMethod)
            {
                case CheckoutSettings.PAYMENT_METHOD_LINK:
                    return OwnProviderRules.IsHttpsLink(method.PaymentLink);
                case CheckoutSettings.PAYMENT_METHOD_PIX:
                    return !string.IsNullOrWhiteSpace(method.BusinessName)
                           && !string.IsNullOrWhiteSpace(method.PixCode)
                           && OwnProviderRules.IsPixKeyTypeSupported(method.PixKeyType)
                           && OwnProviderRules.IsPixKeyValid(method.PixKeyType, method.PixKey);
                case CheckoutSettings.PAYMENT_METHOD_BANK_SLIP:
                    return OwnProviderRules.IsBankSlipValid(method.BankSlipCode);
                default:
                    return false;
            }
        }

        private static bool IsStatusMessagesValid(string method, PaymentStatusMessagesSettings messages)
        {
            if (messages == null || string.IsNullOrWhiteSpace(messages.Mode))
            {
                return false;
            }

            if (string.Equals(messages.Mode, PaymentStatusMessages.MODE_DEFAULT, StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(messages.Mode, PaymentStatusMessages.MODE_CUSTOM, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(messages.Approved))
            {
                return false;
            }

            return string.Equals(method, CheckoutSettings.PAYMENT_METHOD_LINK, StringComparison.Ordinal)
                ? !string.IsNullOrWhiteSpace(messages.Denied)
                : !string.IsNullOrWhiteSpace(messages.Expired);
        }

        private static bool IsTypeValid(string type)
            => string.IsNullOrWhiteSpace(type)
               || string.Equals(type, CheckoutSettings.TYPE_DIGITAL_GOODS, StringComparison.Ordinal)
               || string.Equals(type, CheckoutSettings.TYPE_PHYSICAL_GOODS, StringComparison.Ordinal);

        private static bool IsNotificationScopeValid(JToken scope)
        {
            if (scope == null || scope.Type == JTokenType.Null)
            {
                return true;
            }

            if (scope.Type != JTokenType.String)
            {
                return false;
            }

            var value = scope.Value<string>();
            return string.Equals(value, CheckoutSettings.NOTIFICATION_SCOPE_UNTIL_24H, StringComparison.Ordinal)
                   || string.Equals(value, CheckoutSettings.NOTIFICATION_SCOPE_IN_BLOCK, StringComparison.Ordinal);
        }
    }
}
