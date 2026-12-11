using System;
using System.Collections.Generic;
using Lime.Protocol;
using Newtonsoft.Json.Linq;

namespace Take.Blip.Builder.Actions.Checkout
{
    /// <summary>
    /// Reads the id of the WhatsApp reply button the contact tapped. The button is identified only by its id: the
    /// <c>#wa.interactive.button_reply.id</c> metadata or, for an <c>application/json</c> interactive content,
    /// <c>interactive.button_reply.id</c>. A typed text, even equal to a button title, never yields an id.
    /// </summary>
    internal static class ButtonReplyReader
    {
        private const string BUTTON_REPLY_ID_METADATA = "#wa.interactive.button_reply.id";
        private const string TYPE_KEY = "type";
        private const string INTERACTIVE_KEY = "interactive";
        private const string BUTTON_REPLY_KEY = "button_reply";
        private const string ID_KEY = "id";

        /// <summary>
        /// Returns the tapped button id, or <c>null</c> when the message is not a button reply.
        /// </summary>
        public static string Read(Message message)
        {
            if (message == null)
            {
                return null;
            }

            if (message.Metadata != null
                && message.Metadata.TryGetValue(BUTTON_REPLY_ID_METADATA, out var metadataId)
                && !string.IsNullOrWhiteSpace(metadataId))
            {
                return metadataId;
            }

            if (!(message.Content is JsonDocument content)
                || !MediaType.ApplicationJson.Equals(content.GetMediaType())
                || !string.Equals(GetString(content, TYPE_KEY), INTERACTIVE_KEY, StringComparison.Ordinal))
            {
                return null;
            }

            var buttonReply = GetChild(GetChild(content, INTERACTIVE_KEY), BUTTON_REPLY_KEY);
            var id = GetString(buttonReply, ID_KEY);
            return string.IsNullOrWhiteSpace(id) ? null : id;
        }

        private static object GetChild(object parent, string key)
        {
            switch (parent)
            {
                case IDictionary<string, object> dictionary:
                    return dictionary.TryGetValue(key, out var value) ? value : null;
                case JObject jObject:
                    return jObject[key];
                default:
                    return null;
            }
        }

        private static string GetString(object parent, string key)
        {
            var value = GetChild(parent, key);
            switch (value)
            {
                case string text:
                    return text;
                case JValue jValue when jValue.Type == JTokenType.String:
                    return (string)jValue.Value;
                default:
                    return null;
            }
        }
    }
}
