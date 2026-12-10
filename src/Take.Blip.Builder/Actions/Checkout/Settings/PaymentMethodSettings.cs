namespace Take.Blip.Builder.Actions.Checkout.Settings
{
    /// <summary>
    /// Represents a payment method configured in the payment block.
    /// </summary>
    public class PaymentMethodSettings
    {
        /// <summary>
        /// The payment method: <c>paymentLink</c> or <c>pix</c>.
        /// </summary>
        public string PaymentMethod { get; set; }

        /// <summary>
        /// The provider written inside the method by older editor versions. The provider is chosen once per block, so
        /// when present it must be equal to the block provider; any other value makes the settings invalid.
        /// </summary>
        public string Provider { get; set; }

        /// <summary>
        /// The status messages configured for this payment method.
        /// </summary>
        public PaymentStatusMessagesSettings StatusMessages { get; set; }
    }
}
