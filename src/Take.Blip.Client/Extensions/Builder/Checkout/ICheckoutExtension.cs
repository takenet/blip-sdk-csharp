using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lime.Protocol;
using Takenet.Iris.Messaging.Payment;

namespace Take.Blip.Client.Extensions.Builder.Checkout
{
    /// <summary>
    /// Defines the client for the payment checkout commands, handled by the payment application through the Iris server.
    /// </summary>
    public interface ICheckoutExtension
    {
        /// <summary>
        /// Sends the <c>SET /iris/payment/link</c> command that asks the payment application to create a checkout.
        /// </summary>
        /// <param name="request">The checkout request document sent to the payment application.</param>
        /// <param name="commandMetadata">The envelope metadata that every payment command must carry, for example the send-to-server flag.</param>
        /// <param name="cancellationToken">The cancellation token, already bound to the caller timeout.</param>
        /// <returns>The raw response command, so the caller can classify success and failure without relying on exceptions.</returns>
        Task<Command> CreatePaymentCheckoutAsync(PaymentCheckoutRequest request, IDictionary<string, string> commandMetadata, CancellationToken cancellationToken);

        /// <summary>
        /// Sends the <c>SET /iris/payment/customer/last-card</c> command that asks the payment application for the last card
        /// saved by the contact of a checkout.
        /// </summary>
        /// <param name="request">The last card request document sent to the payment application.</param>
        /// <param name="commandMetadata">The envelope metadata that every payment command must carry, for example the send-to-server flag.</param>
        /// <param name="cancellationToken">The cancellation token, already bound to the caller timeout.</param>
        /// <returns>The raw response command, so the caller can classify success and failure without relying on exceptions.</returns>
        Task<Command> GetCustomerLastCardAsync(CustomerLastCardRequest request, IDictionary<string, string> commandMetadata, CancellationToken cancellationToken);

        /// <summary>
        /// Sends the <c>SET /iris/payment/saved-card</c> command that asks the payment application to pay a checkout with the
        /// saved card.
        /// </summary>
        /// <param name="request">The saved card payment request document sent to the payment application.</param>
        /// <param name="commandMetadata">The envelope metadata that every payment command must carry, for example the send-to-server flag.</param>
        /// <param name="cancellationToken">The cancellation token, already bound to the caller timeout.</param>
        /// <returns>The raw response command, so the caller can classify success and failure without relying on exceptions.</returns>
        Task<Command> PayWithSavedCardAsync(SavedCardPaymentRequest request, IDictionary<string, string> commandMetadata, CancellationToken cancellationToken);

        /// <summary>
        /// Sends the <c>DELETE /iris/payment/notification/{purchaseId}</c> command, without a document, that tells the payment
        /// application the contact left the payment block, so the next status notifications of the checkout are not sent.
        /// </summary>
        /// <param name="purchaseId">The checkout identifier.</param>
        /// <param name="commandMetadata">The envelope metadata that every payment command must carry, for example the send-to-server flag.</param>
        /// <param name="cancellationToken">The cancellation token, already bound to the caller timeout.</param>
        /// <returns>The raw response command, so the caller can classify success and failure without relying on exceptions.</returns>
        Task<Command> DeletePaymentNotificationAsync(string purchaseId, IDictionary<string, string> commandMetadata, CancellationToken cancellationToken);
    }
}
