using System;
using System.Text;
using System.Text.RegularExpressions;
using Take.Blip.Builder.Actions.Checkout.Settings;

namespace Take.Blip.Builder.Actions.Checkout
{
    /// <summary>
    /// Value rules of the own provider settings: payment link, Pix key for its type, bank slip and order number.
    /// The own provider has no server behind it, so these rules are the only barrier before the order reaches the contact.
    /// </summary>
    internal static class OwnProviderRules
    {
        private const int CPF_LENGTH = 11;
        private const int CNPJ_LENGTH = 14;
        private const int BANK_SLIP_MIN_LENGTH = 47;
        private const int BANK_SLIP_MAX_LENGTH = 48;
        private const int MAX_REFERENCE_ID_LENGTH = 35;

        private const string META_KEY_TYPE_CPF = "CPF";
        private const string META_KEY_TYPE_CNPJ = "CNPJ";
        private const string META_KEY_TYPE_EMAIL = "EMAIL";
        private const string META_KEY_TYPE_PHONE = "PHONE";
        private const string META_KEY_TYPE_EVP = "EVP";

        private static readonly Regex EmailRegex = new Regex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.CultureInvariant, Constants.REGEX_TIMEOUT);

        /// <summary>
        /// Whether the value is an absolute <c>https</c> address with a host. Rejects <c>http:</c>, <c>javascript:</c>,
        /// <c>data:</c> and relative addresses.
        /// </summary>
        public static bool IsHttpsLink(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            return Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
                   && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)
                   && !string.IsNullOrEmpty(uri.Host);
        }

        /// <summary>
        /// Whether the key type is one of the supported own provider Pix key types.
        /// </summary>
        public static bool IsPixKeyTypeSupported(string keyType) => MapPixKeyType(keyType) != null;

        /// <summary>
        /// Whether the Pix key is valid for its type: CPF with 11 and CNPJ with 14 digits, not all equal, after removing
        /// any non digit; e-mail by the block rule; phone and random only not empty.
        /// </summary>
        public static bool IsPixKeyValid(string keyType, string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return false;
            }

            var trimmed = key.Trim();
            switch (keyType)
            {
                case CheckoutSettings.PIX_KEY_TYPE_CPF:
                    return IsDocumentValid(DigitsOnly(trimmed), CPF_LENGTH);
                case CheckoutSettings.PIX_KEY_TYPE_CNPJ:
                    return IsDocumentValid(DigitsOnly(trimmed), CNPJ_LENGTH);
                case CheckoutSettings.PIX_KEY_TYPE_EMAIL:
                    return EmailRegex.IsMatch(trimmed);
                case CheckoutSettings.PIX_KEY_TYPE_PHONE:
                case CheckoutSettings.PIX_KEY_TYPE_RANDOM:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Maps the own provider Pix key type to the Meta order <c>key_type</c>; <c>random</c> becomes <c>EVP</c>.
        /// Returns <c>null</c> for an unsupported type.
        /// </summary>
        public static string MapPixKeyType(string keyType)
        {
            switch (keyType)
            {
                case CheckoutSettings.PIX_KEY_TYPE_CPF:
                    return META_KEY_TYPE_CPF;
                case CheckoutSettings.PIX_KEY_TYPE_CNPJ:
                    return META_KEY_TYPE_CNPJ;
                case CheckoutSettings.PIX_KEY_TYPE_EMAIL:
                    return META_KEY_TYPE_EMAIL;
                case CheckoutSettings.PIX_KEY_TYPE_PHONE:
                    return META_KEY_TYPE_PHONE;
                case CheckoutSettings.PIX_KEY_TYPE_RANDOM:
                    return META_KEY_TYPE_EVP;
                default:
                    return null;
            }
        }

        /// <summary>
        /// Whether the bank slip code has 47 or 48 digits after removing any non digit.
        /// </summary>
        public static bool IsBankSlipValid(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                return false;
            }

            var length = DigitsOnly(code).Length;
            return length == BANK_SLIP_MIN_LENGTH || length == BANK_SLIP_MAX_LENGTH;
        }

        /// <summary>
        /// Whether the order number, already replaced by the engine, is empty (a generated number is used) or has up to
        /// 35 ASCII letters, digits, <c>_</c>, <c>-</c> or <c>.</c>. The value is never cut nor changed.
        /// </summary>
        public static bool IsReferenceIdValid(string referenceId)
        {
            if (string.IsNullOrWhiteSpace(referenceId))
            {
                return true;
            }

            if (referenceId.Length > MAX_REFERENCE_ID_LENGTH)
            {
                return false;
            }

            for (var i = 0; i < referenceId.Length; i++)
            {
                if (!IsReferenceIdChar(referenceId[i]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Returns only the ASCII digits of the value.
        /// </summary>
        public static string DigitsOnly(string value)
        {
            var builder = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] >= '0' && value[i] <= '9')
                {
                    builder.Append(value[i]);
                }
            }

            return builder.ToString();
        }

        private static bool IsDocumentValid(string digits, int length)
        {
            if (digits.Length != length)
            {
                return false;
            }

            for (var i = 1; i < digits.Length; i++)
            {
                if (digits[i] != digits[0])
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsReferenceIdChar(char value)
            => (value >= 'a' && value <= 'z')
               || (value >= 'A' && value <= 'Z')
               || (value >= '0' && value <= '9')
               || value == '_'
               || value == '-'
               || value == '.';
    }
}
