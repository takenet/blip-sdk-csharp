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
    }
}
