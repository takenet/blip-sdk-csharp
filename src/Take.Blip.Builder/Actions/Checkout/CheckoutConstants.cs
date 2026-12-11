using System;
using System.Collections.Generic;

namespace Take.Blip.Builder.Actions.Checkout
{
    /// <summary>
    /// Constants shared by the Payments action for the Checkout provider.
    /// </summary>
    internal static class CheckoutConstants
    {
        public const string DEFAULT_OUTPUT_VARIABLE = "payment";
        public const string PAYMENT_KEY_VARIABLE = "paymentKey";
        public const string PAYMENT_PENDING_VARIABLE = "paymentPending";
        public const string PAYMENT_NOTICE_VARIABLE = "paymentNotice";

        public const string PAYMENT_LINK_URI = "/iris/payment/link";

        public const string STATUS_SENT = "sent";
        public const string STATUS_FREE_TEXT = "free_text";
        public const string STATUS_ERROR = "error";

        public const string ERROR_INVALID_SETTINGS = "invalid_settings";
        public const string ERROR_CHANNEL_NOT_SUPPORTED = "channel_not_supported";
        public const string ERROR_DEPENDENCY_UNAVAILABLE = "dependency_unavailable";
        public const string ERROR_PIX_CODE_EMPTY = "pix_code_empty";

        public const string TUNNEL_DOMAIN = "tunnel.msging.net";
        public const string TUNNEL_OWNER_METADATA = "#tunnel.owner";
        public const string TUNNEL_ORIGINATOR_METADATA = "#tunnel.originator";

        public static readonly TimeSpan NoticeExpiration = TimeSpan.FromHours(24);
        public static readonly TimeSpan PaymentKeyExpiration = TimeSpan.FromHours(24);
        public static readonly TimeSpan DefaultCommandTimeout = TimeSpan.FromSeconds(10);

        /// <summary>
        /// The stable error codes the payment application may return; any other failure maps to
        /// <see cref="ERROR_DEPENDENCY_UNAVAILABLE"/>.
        /// </summary>
        public static readonly HashSet<string> StableErrorCodes = new HashSet<string>(StringComparer.Ordinal)
        {
            "not_allowed",
            "invalid_request",
            "seller_not_found",
            "seller_inactive",
            "pix_code_empty",
            "checkout_not_found",
            "card_not_found",
            "dependency_unavailable"
        };
    }
}
