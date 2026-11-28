// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using System.Collections.Generic;
using Chess.Protocol;

namespace ChessClient.Net
{
    /// <summary>
    /// Passes received messages to the handlers registered for their type.
    /// Not thread-safe: use it from one thread (in Unity, the main thread).
    /// </summary>
    public sealed class MessageRouter
    {
        private readonly Dictionary<string, List<Action<MessageEnvelope>>> _handlers =
            new Dictionary<string, List<Action<MessageEnvelope>>>();

        private readonly Action<string> _reportProblem;

        public MessageRouter(Action<string> reportProblem)
        {
            _reportProblem = reportProblem ?? throw new ArgumentNullException(nameof(reportProblem));
        }

        /// <summary>
        /// Registers a handler. Dispose the result to remove it, for example in OnDestroy,
        /// because the router outlives the scenes.
        /// </summary>
        public IDisposable On(string type, Action<MessageEnvelope> handler)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));
            if (handler == null) throw new ArgumentNullException(nameof(handler));

            if (!_handlers.TryGetValue(type, out List<Action<MessageEnvelope>> list))
            {
                list = new List<Action<MessageEnvelope>>();
                _handlers.Add(type, list);
            }

            list.Add(handler);
            return new Subscription(list, handler);
        }

        /// <summary>Registers a handler that receives the payload as <typeparamref name="T"/>.</summary>
        public IDisposable On<T>(string type, Action<T, MessageEnvelope> handler) where T : class
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));

            return On(type, envelope =>
            {
                if (ProtocolCodec.TryReadPayload(envelope, out T payload)) handler(payload, envelope);
                else _reportProblem($"The payload of \"{envelope.Type}\" is not a valid {typeof(T).Name}.");
            });
        }

        public void Dispatch(MessageEnvelope envelope)
        {
            if (!_handlers.TryGetValue(envelope.Type, out List<Action<MessageEnvelope>> list) || list.Count == 0)
            {
                _reportProblem($"No handler for \"{envelope.Type}\".");
                return;
            }

            // A copy, because a handler may add or remove handlers.
            foreach (Action<MessageEnvelope> handler in list.ToArray())
            {
                try
                {
                    handler(envelope);
                }
                // One failing handler must not stop the others.
                catch (Exception exception)
                {
                    _reportProblem($"A handler for \"{envelope.Type}\" failed: {exception}");
                }
            }
        }

        private sealed class Subscription : IDisposable
        {
            private List<Action<MessageEnvelope>> _list;
            private readonly Action<MessageEnvelope> _handler;

            public Subscription(List<Action<MessageEnvelope>> list, Action<MessageEnvelope> handler)
            {
                _list = list;
                _handler = handler;
            }

            public void Dispose()
            {
                _list?.Remove(_handler);
                _list = null;
            }
        }
    }
}
