namespace Take.Blip.Builder.Actions.Checkout.Settings
{
    /// <summary>
    /// Represents a payment method configured in the payment block.
    /// </summary>
    public class PaymentMethodSettings
    {
        /// <summary>
        /// The payment method: <c>paymentLink</c> or <c>pix</c>; with the own provider, also <c>bankSlip</c>.
        /// </summary>
        public string PaymentMethod { get; set; }

        /// <summary>
        /// The provider written inside the method by older editor versions. The provider is chosen once per block, so
        /// when present it must be equal to the block provider; any other value makes the settings invalid.
        /// </summary>
        public string Provider { get; set; }

        /// <summary>
        /// The status messages configured for this payment method. Required with the Checkout provider and forbidden with
        /// the own provider, which has no status notification.
        /// </summary>
        public PaymentStatusMessagesSettings StatusMessages { get; set; }

        /// <summary>
        /// The own provider payment link. Must be an absolute <c>https</c> address.
        /// </summary>
        public string PaymentLink { get; set; }

        /// <summary>
        /// The own provider Pix receiver name, sent as the Pix <c>merchant_name</c>.
        /// </summary>
        public string BusinessName { get; set; }

        /// <summary>
        /// The own provider Pix key type: <c>cpf</c>, <c>cnpj</c>, <c>email</c>, <c>phone</c> or <c>random</c>.
        /// </summary>
        public string PixKeyType { get; set; }

        /// <summary>
        /// The own provider Pix key, valid for its type.
        /// </summary>
        public string PixKey { get; set; }

        /// <summary>
        /// The own provider Pix copy-and-paste code.
        /// </summary>
        public string PixCode { get; set; }

        /// <summary>
        /// The own provider bank slip digitable line, with 47 or 48 digits.
        /// </summary>
        public string BankSlipCode { get; set; }
    }
}
