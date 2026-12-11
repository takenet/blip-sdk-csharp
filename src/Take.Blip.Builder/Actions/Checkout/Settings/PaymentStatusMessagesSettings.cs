namespace Take.Blip.Builder.Actions.Checkout.Settings
{
    /// <summary>
    /// Represents the status messages configured for a payment method.
    /// </summary>
    public class PaymentStatusMessagesSettings
    {
        /// <summary>
        /// The messages mode: <c>default</c> or <c>custom</c>.
        /// </summary>
        public string Mode { get; set; }

        /// <summary>
        /// The custom message sent when the payment is approved.
        /// </summary>
        public string Approved { get; set; }

        /// <summary>
        /// The custom message sent when the payment link is denied. Only used by the payment link method.
        /// </summary>
        public string Denied { get; set; }

        /// <summary>
        /// The custom message sent when the Pix code expires. Only used by the Pix method.
        /// </summary>
        public string Expired { get; set; }
    }
}
