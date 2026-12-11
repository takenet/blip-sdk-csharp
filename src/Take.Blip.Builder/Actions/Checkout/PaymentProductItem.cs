namespace Take.Blip.Builder.Actions.Checkout
{
    /// <summary>
    /// Represents a product item after it is read and normalized by the <see cref="PaymentProductsReader"/>.
    /// </summary>
    internal sealed class PaymentProductItem
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="PaymentProductItem"/> class.
        /// </summary>
        public PaymentProductItem(string description, int quantity, long amount, string retailerId)
        {
            Description = description;
            Quantity = quantity;
            Amount = amount;
            RetailerId = retailerId;
        }

        /// <summary>The item description sent to the payment application and shown in the order.</summary>
        public string Description { get; }

        /// <summary>The item quantity.</summary>
        public int Quantity { get; }

        /// <summary>The item unit amount, in cents.</summary>
        public long Amount { get; }

        /// <summary>The retailer id shown in the order details.</summary>
        public string RetailerId { get; }
    }
}
