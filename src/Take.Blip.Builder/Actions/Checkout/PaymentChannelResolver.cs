using System;
using Takenet.Iris.Messaging.Payment;

namespace Take.Blip.Builder.Actions.Checkout
{
    /// <summary>
    /// Resolves the payment channel from the contact message domain, including the tunnel originator domain.
    /// </summary>
    internal static class PaymentChannelResolver
    {
        private const string WHATSAPP_DOMAIN = "wa.gw.msging.net";
        private const string MESSENGER_DOMAIN = "messenger.gw.msging.net";
        private const string INSTAGRAM_DOMAIN = "instagram.gw.msging.net";
        private const string BLIPCHAT_DOMAIN = "0mn.io";

        /// <summary>
        /// Resolves the channel for the current context.
        /// </summary>
        public static string Resolve(IContext context)
        {
            var message = context?.Input?.Message;
            var domain = message?.From?.Domain;

            if (string.Equals(domain, CheckoutConstants.TUNNEL_DOMAIN, StringComparison.OrdinalIgnoreCase)
                && message.Metadata != null
                && message.Metadata.TryGetValue(CheckoutConstants.TUNNEL_ORIGINATOR_METADATA, out var originator)
                && !string.IsNullOrWhiteSpace(originator))
            {
                domain = ExtractDomain(originator);
            }

            return MapDomain(domain);
        }

        private static string ExtractDomain(string identity)
        {
            var at = identity.IndexOf('@');
            if (at < 0 || at == identity.Length - 1)
            {
                return identity;
            }

            var domain = identity.Substring(at + 1);
            var slash = domain.IndexOf('/');
            return slash >= 0 ? domain.Substring(0, slash) : domain;
        }

        private static string MapDomain(string domain)
        {
            if (string.Equals(domain, WHATSAPP_DOMAIN, StringComparison.OrdinalIgnoreCase))
            {
                return PaymentCheckoutRequest.CHANNEL_WHATSAPP;
            }

            if (string.Equals(domain, MESSENGER_DOMAIN, StringComparison.OrdinalIgnoreCase))
            {
                return PaymentCheckoutRequest.CHANNEL_MESSENGER;
            }

            if (string.Equals(domain, INSTAGRAM_DOMAIN, StringComparison.OrdinalIgnoreCase))
            {
                return PaymentCheckoutRequest.CHANNEL_INSTAGRAM;
            }

            if (string.Equals(domain, BLIPCHAT_DOMAIN, StringComparison.OrdinalIgnoreCase))
            {
                return PaymentCheckoutRequest.CHANNEL_BLIPCHAT;
            }

            return PaymentCheckoutRequest.CHANNEL_OTHER;
        }
    }
}
