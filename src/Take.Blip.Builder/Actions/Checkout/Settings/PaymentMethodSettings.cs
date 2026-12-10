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
        /// The status messages configured for this payment method.
        /// </summary>
        public PaymentStatusMessagesSettings StatusMessages { get; set; }
    }
}
