using System;
using System.Security.Cryptography;
using System.Text;

namespace Take.Blip.Builder.Actions.Checkout
{
    /// <summary>
    /// Creates the idempotency key of the saved card payment: stable for the same contact message, so a redelivery of
    /// the message never pays twice, and different between messages.
    /// </summary>
    internal static class SavedCardIdempotencyKey
    {
        private const int GUID_LENGTH = 16;

        /// <summary>
        /// Returns the first 16 bytes of the SHA-256 of <c>purchaseId + ":" + messageId</c> as a GUID in the <c>N</c>
        /// format; without a message id, a new random GUID.
        /// </summary>
        public static string Create(string purchaseId, string messageId)
        {
            if (string.IsNullOrWhiteSpace(messageId))
            {
                return Guid.NewGuid().ToString("N");
            }

            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(purchaseId + ":" + messageId));
                var bytes = new byte[GUID_LENGTH];
                Buffer.BlockCopy(hash, 0, bytes, 0, GUID_LENGTH);
                return new Guid(bytes).ToString("N");
            }
        }
    }
}
