namespace Take.Blip.Builder.Actions.Checkout
{
    /// <summary>
    /// Truncates text to a maximum length without splitting a surrogate pair (for example an emoji).
    /// </summary>
    internal static class TextLimiter
    {
        /// <summary>
        /// Returns the value truncated to <paramref name="maxLength"/> characters.
        /// </summary>
        public static string Truncate(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
            {
                return value;
            }

            var end = maxLength;
            if (char.IsHighSurrogate(value[end - 1]))
            {
                end--;
            }

            return value.Substring(0, end);
        }
    }
}
