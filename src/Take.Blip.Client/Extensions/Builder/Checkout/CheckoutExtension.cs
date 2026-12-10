using System;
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
        private const string CUSTOMER_LAST_CARD_URI = "/iris/payment/customer/last-card";
        private const string SAVED_CARD_URI = "/iris/payment/saved-card";
        private const string PAYMENT_NOTIFICATION_URI_PREFIX = "/iris/payment/notification/";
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
            => SendSetAsync(PAYMENT_LINK_URI, request, commandMetadata, cancellationToken);

        /// <inheritdoc />
        public Task<Command> GetCustomerLastCardAsync(CustomerLastCardRequest request, IDictionary<string, string> commandMetadata, CancellationToken cancellationToken)
            => SendSetAsync(CUSTOMER_LAST_CARD_URI, request, commandMetadata, cancellationToken);

        /// <inheritdoc />
        public Task<Command> PayWithSavedCardAsync(SavedCardPaymentRequest request, IDictionary<string, string> commandMetadata, CancellationToken cancellationToken)
            => SendSetAsync(SAVED_CARD_URI, request, commandMetadata, cancellationToken);

        /// <inheritdoc />
        public Task<Command> DeletePaymentNotificationAsync(string purchaseId, IDictionary<string, string> commandMetadata, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(purchaseId))
            {
                throw new ArgumentException("The purchase id is required.", nameof(purchaseId));
            }

            var command = CreateDeleteCommandRequest(PAYMENT_NOTIFICATION_URI_PREFIX + Uri.EscapeDataString(purchaseId), PaymentAddress);
            return SendAsync(command, commandMetadata, cancellationToken);
        }

        private Task<Command> SendSetAsync(string uri, Document resource, IDictionary<string, string> commandMetadata, CancellationToken cancellationToken)
        {
            var command = new Command(EnvelopeId.NewId())
            {
                To = PaymentAddress,
                Method = CommandMethod.Set,
                Uri = new LimeUri(uri),
                Resource = resource
            };

            return SendAsync(command, commandMetadata, cancellationToken);
        }

        private Task<Command> SendAsync(Command command, IDictionary<string, string> commandMetadata, CancellationToken cancellationToken)
        {
            if (commandMetadata != null && commandMetadata.Count > 0)
            {
                command.Metadata = new Dictionary<string, string>(commandMetadata);
            }

            return Sender.ProcessCommandAsync(command, cancellationToken);
        }
    }
}
