using Newtonsoft.Json.Linq;
using Take.Blip.Builder.Models;

namespace Take.Blip.Builder.Actions.Checkout.Settings
{
    /// <summary>
    /// Settings of the Payments action for the Checkout provider.
    /// </summary>
    public class CheckoutSettings : IValidable
    {
        /// <summary>The <c>checkout</c> payment provider.</summary>
        public const string PROVIDER_CHECKOUT = "checkout";

        /// <summary>The own payment provider: the order is built from the block settings, without any command.</summary>
        public const string PROVIDER_OWN = "ownProvider";

        /// <summary>The payment link method.</summary>
        public const string PAYMENT_METHOD_LINK = "paymentLink";

        /// <summary>The Pix method.</summary>
        public const string PAYMENT_METHOD_PIX = "pix";

        /// <summary>The bank slip method, only supported by the own provider.</summary>
        public const string PAYMENT_METHOD_BANK_SLIP = "bankSlip";

        /// <summary>The CPF Pix key type of the own provider.</summary>
        public const string PIX_KEY_TYPE_CPF = "cpf";

        /// <summary>The CNPJ Pix key type of the own provider.</summary>
        public const string PIX_KEY_TYPE_CNPJ = "cnpj";

        /// <summary>The e-mail Pix key type of the own provider.</summary>
        public const string PIX_KEY_TYPE_EMAIL = "email";

        /// <summary>The phone Pix key type of the own provider.</summary>
        public const string PIX_KEY_TYPE_PHONE = "phone";

        /// <summary>The random Pix key type of the own provider.</summary>
        public const string PIX_KEY_TYPE_RANDOM = "random";

        /// <summary>The only supported currency.</summary>
        public const string CURRENCY_BRL = "BRL";

        /// <summary>The digital goods product type.</summary>
        public const string TYPE_DIGITAL_GOODS = "digital-goods";

        /// <summary>The physical goods product type.</summary>
        public const string TYPE_PHYSICAL_GOODS = "physical-goods";

        /// <summary>Notifications sent even after the contact leaves the block (default).</summary>
        public const string NOTIFICATION_SCOPE_UNTIL_24H = "until_24h";

        /// <summary>Notifications sent only while the contact waits in the block.</summary>
        public const string NOTIFICATION_SCOPE_IN_BLOCK = "in_block";

        /// <summary>
        /// Whether this execution processes the saved card response (the block exit). <c>false</c> on entry.
        /// </summary>
        public bool ProcessSavedCardResponse { get; set; }

        /// <summary>
        /// The payment provider: <c>checkout</c> or <c>ownProvider</c>.
        /// </summary>
        public string Provider { get; set; }

        /// <summary>
        /// The merchant identifier, required with the Checkout provider and forbidden with the own provider.
        /// </summary>
        public string Merchant { get; set; }

        /// <summary>
        /// The own provider order number, usually a flow variable already replaced by the engine. Up to 35 letters, digits,
        /// <c>_</c>, <c>-</c> or <c>.</c>; when empty, <c>REF</c> followed by the Unix time in milliseconds is used.
        /// Ignored with Checkout.
        /// </summary>
        public string ReferenceId { get; set; }

        /// <summary>
        /// The currency, must be <c>BRL</c>.
        /// </summary>
        public string Currency { get; set; }

        /// <summary>
        /// The product type: <c>digital-goods</c> (default) or <c>physical-goods</c>.
        /// </summary>
        public string Type { get; set; }

        /// <summary>
        /// The order header text. Not sent when empty.
        /// </summary>
        public string Header { get; set; }

        /// <summary>
        /// The order body text, required.
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// The order footer text. Not sent when empty.
        /// </summary>
        public string Footer { get; set; }

        /// <summary>
        /// The products, as a literal list or as text replaced by a flow variable holding a JSON array.
        /// Read as a token so an invalid shape becomes an error output instead of a deserialization exception.
        /// </summary>
        public JToken Products { get; set; }

        /// <summary>
        /// The configured payment methods, one or two, without repetition.
        /// </summary>
        public PaymentMethodSettings[] PaymentMethods { get; set; }

        /// <summary>
        /// Whether to offer the saved card. Only used with the Checkout provider, the payment link method and the WhatsApp
        /// channel; ignored otherwise.
        /// </summary>
        public bool SavedCardOffer { get; set; }

        /// <summary>
        /// The output variable name, default <c>payment</c>.
        /// </summary>
        public string OutputVariable { get; set; }

        /// <summary>
        /// When notifications are sent: <c>until_24h</c> (default) or <c>in_block</c>. Ignored with the own provider.
        /// Read as a token so an invalid shape becomes an error output instead of a deserialization exception.
        /// </summary>
        public JToken NotificationScope { get; set; }

        /// <summary>
        /// Intentionally does not throw: the Payments action validates the settings itself and turns an invalid
        /// configuration into an error output, so the engine never surfaces an exception for this action.
        /// </summary>
        public void Validate()
        {
        }
    }
}
