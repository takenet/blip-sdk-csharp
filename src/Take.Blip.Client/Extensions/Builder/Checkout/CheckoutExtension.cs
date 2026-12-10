using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lime.Protocol;
using Takenet.Iris.Messaging.Payment;

namespace Take.Blip.Client.Extensions.Builder.Checkout
{
    /// <summary>
    /// Sends the payment checkout commands to the payment application address through the Iris server.
    /// </summary>
    public class CheckoutExtension : ExtensionBase, ICheckoutExtension
    {
        private const string PAYMENT_LINK_URI = "/iris/payment/link";
        private static readonly Node PaymentAddress = Node.Parse($"postmaster@payment.{Constants.DEFAULT_DOMAIN}");

        /// <summary>
        /// Initializes a new instance of the <see cref="CheckoutExtension"/> class.
        /// </summary>
        /// <param name="sender">The sender used to process the commands.</param>
        public CheckoutExtension(ISender sender) : base(sender)
        {
        }

        /// <inheritdoc />
        public Task<Command> CreatePaymentCheckoutAsync(PaymentCheckoutRequest request, IDictionary<string, string> commandMetadata, CancellationToken cancellationToken)
        {
            var command = new Command(EnvelopeId.NewId())
            {
                To = PaymentAddress,
                Method = CommandMethod.Set,
                Uri = new LimeUri(PAYMENT_LINK_URI),
                Resource = request
            };

            if (commandMetadata != null && commandMetadata.Count > 0)
            {
                command.Metadata = new Dictionary<string, string>(commandMetadata);
            }

            return Sender.ProcessCommandAsync(command, cancellationToken);
        }
    }
}
