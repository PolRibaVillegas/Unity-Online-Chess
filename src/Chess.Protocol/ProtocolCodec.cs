using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Chess.Protocol
{
    /// <summary>
    /// Turns messages into JSON text and back. Client and server both use it.
    /// Received text is untrusted, so the Try methods report failure instead of throwing.
    /// </summary>
    public static class ProtocolCodec
    {
        /// <summary>The deepest nesting accepted in a received message.</summary>
        public const int MaxDepth = 32;

        /// <param name="payload">A payload object from <c>Chess.Protocol.Messages</c>, or null for none.</param>
        public static string Encode(string type, string id = null, object payload = null)
        {
            JObject body = payload == null ? null : JObject.FromObject(payload, CreateSerializer());
            return Encode(new MessageEnvelope(type, id, body));
        }

        public static string Encode(MessageEnvelope envelope)
        {
            if (envelope == null) throw new ArgumentNullException(nameof(envelope));

            var json = new JObject { ["type"] = envelope.Type };
            if (envelope.Id != null) json["id"] = envelope.Id;
            // A JObject that already has a parent is copied, so the envelope is not modified.
            json["payload"] = envelope.Payload;

            return json.ToString(Formatting.None);
        }

        /// <summary>
        /// Reads an envelope. The type is not checked against <see cref="MessageTypes"/>;
        /// the receiver decides what it handles.
        /// </summary>
        /// <param name="error">Why decoding failed, or null on success.</param>
        public static bool TryDecode(string text, out MessageEnvelope envelope, out string error)
        {
            envelope = null;

            if (!TryParseObject(text, out JObject json, out error)) return false;

            JToken type = json["type"];
            if (type == null || type.Type != JTokenType.String || ((string)type).Length == 0)
            {
                error = "\"type\" must be a non-empty string.";
                return false;
            }

            JToken id = json["id"];
            if (id != null && id.Type != JTokenType.String && id.Type != JTokenType.Null)
            {
                error = "\"id\" must be a string.";
                return false;
            }

            JToken payload = json["payload"];
            if (payload != null && payload.Type != JTokenType.Object && payload.Type != JTokenType.Null)
            {
                error = "\"payload\" must be an object.";
                return false;
            }

            envelope = new MessageEnvelope((string)type, (string)id, payload as JObject);
            error = null;
            return true;
        }

        /// <summary>
        /// Reads the payload as <typeparamref name="T"/>. Unknown fields are ignored.
        /// Fails when a required field is missing or null, or a value cannot be converted.
        /// Passing this check does not make the values valid: the receiver still checks them.
        /// </summary>
        public static bool TryReadPayload<T>(MessageEnvelope envelope, out T payload) where T : class
        {
            if (envelope == null) throw new ArgumentNullException(nameof(envelope));

            return TryConvert(envelope.Payload, out payload);
        }

        /// <summary>Writes the JSON body of an HTTP request or reply, which has no envelope.</summary>
        public static string EncodeBody(object body)
        {
            if (body == null) throw new ArgumentNullException(nameof(body));

            return JObject.FromObject(body, CreateSerializer()).ToString(Formatting.None);
        }

        /// <summary>
        /// Reads the JSON body of an HTTP request or reply, with the same rules as
        /// <see cref="TryReadPayload{T}"/>.
        /// </summary>
        public static bool TryDecodeBody<T>(string text, out T body) where T : class
        {
            body = null;

            return TryParseObject(text, out JObject json, out _) && TryConvert(json, out body);
        }

        private static bool TryParseObject(string text, out JObject json, out string error)
        {
            json = null;

            if (string.IsNullOrWhiteSpace(text))
            {
                error = "The message is empty.";
                return false;
            }

            try
            {
                using (var reader = new JsonTextReader(new StringReader(text)))
                {
                    // Without this, text that looks like a date would be rewritten.
                    reader.DateParseHandling = DateParseHandling.None;
                    reader.MaxDepth = MaxDepth;

                    json = JObject.Load(reader);

                    if (reader.Read())
                    {
                        error = "There is extra content after the message.";
                        return false;
                    }
                }
            }
            // Deliberately broad: no input may make the caller throw.
            catch (Exception exception)
            {
                error = "The message is not a valid JSON object: " + exception.Message;
                return false;
            }

            error = null;
            return true;
        }

        private static bool TryConvert<T>(JObject json, out T value) where T : class
        {
            try
            {
                value = json.ToObject<T>(CreateSerializer());
                return value != null;
            }
            // Deliberately broad, for the same reason as in TryParseObject.
            catch (Exception)
            {
                value = null;
                return false;
            }
        }

        // A new serializer each time: it ignores global JsonConvert settings and is never shared between threads.
        private static JsonSerializer CreateSerializer()
        {
            return JsonSerializer.Create(new JsonSerializerSettings
            {
                // Never let a message choose which .NET type gets created.
                TypeNameHandling = TypeNameHandling.None,
                MetadataPropertyHandling = MetadataPropertyHandling.Ignore,
                DateParseHandling = DateParseHandling.None
            });
        }
    }
}
