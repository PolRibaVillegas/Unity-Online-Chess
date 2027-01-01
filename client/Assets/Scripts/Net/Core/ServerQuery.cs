// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using Chess.Protocol;
using Chess.Protocol.Messages;

namespace ChessClient.Net
{
    public enum QueryState
    {
        /// <summary>Nothing has been asked yet.</summary>
        None,
        Loading,

        /// <summary><see cref="ServerQuery{T}.Result"/> is the server's answer.</summary>
        Loaded,

        /// <summary>There is no answer: no connection, or the server could not give one.</summary>
        Failed
    }

    /// <summary>
    /// Asks the server for something to show, such as the leaderboard. Only the reply to the latest
    /// request counts. It must live as long as the connection, so that a reply always has a handler.
    /// </summary>
    public sealed class ServerQuery<T> : IDisposable where T : class
    {
        private readonly Func<string, object, string> _send;
        private readonly Action<string> _reportProblem;
        private readonly string _requestType;
        private readonly IDisposable _replies;
        private readonly IDisposable _errors;

        // Of the latest request, while it waits for its reply.
        private string _id;

        /// <param name="send">Sends a message and returns its id, or null when nothing was sent.
        /// <c>NetworkClient.Send</c> fits.</param>
        /// <param name="reportProblem">Told about refusals and replies that cannot be read.</param>
        public ServerQuery(
            MessageRouter router, Func<string, object, string> send, Action<string> reportProblem,
            string requestType, string replyType)
        {
            if (router == null) throw new ArgumentNullException(nameof(router));

            _send = send ?? throw new ArgumentNullException(nameof(send));
            _reportProblem = reportProblem ?? throw new ArgumentNullException(nameof(reportProblem));
            _requestType = requestType ?? throw new ArgumentNullException(nameof(requestType));
            _replies = router.On(replyType, OnReply);
            _errors = router.On<ErrorPayload>(MessageTypes.Error, OnError);
        }

        public QueryState State { get; private set; }

        /// <summary>The answer, or null unless <see cref="State"/> is <see cref="QueryState.Loaded"/>.</summary>
        public T Result { get; private set; }

        /// <summary>Raised after <see cref="State"/> or <see cref="Result"/> changed.</summary>
        public event Action Changed;

        /// <summary>Asks again. The earlier answer is dropped, so an old one is never taken for the new one.</summary>
        public void Load(object payload = null)
        {
            _id = _send(_requestType, payload);
            Set(_id == null ? QueryState.Failed : QueryState.Loading, null);
        }

        /// <summary>
        /// Asks again, but keeps the earlier answer until the new one comes. For something that changes
        /// all the time. Does nothing while a request is waiting for its reply.
        /// </summary>
        public void Refresh()
        {
            if (_id != null) return;

            _id = _send(_requestType, null);
            if (_id == null) Set(QueryState.Failed, null);
        }

        /// <summary>Tells it how the connection changed: a lost connection loses the reply.</summary>
        public void OnConnectionStateChanged(ConnectionState state)
        {
            if (state != ConnectionState.Connected && _id != null) Finish(QueryState.Failed, null);
        }

        /// <summary>Stops listening to the router.</summary>
        public void Dispose()
        {
            _replies.Dispose();
            _errors.Dispose();
        }

        private void OnReply(MessageEnvelope envelope)
        {
            // The reply to an earlier request.
            if (_id == null || envelope.Id != _id) return;

            if (ProtocolCodec.TryReadPayload(envelope, out T result))
            {
                Finish(QueryState.Loaded, result);
                return;
            }

            _reportProblem($"The payload of \"{envelope.Type}\" is not a valid {typeof(T).Name}.");
            Finish(QueryState.Failed, null);
        }

        private void OnError(ErrorPayload error, MessageEnvelope envelope)
        {
            // Errors for other requests are not ours.
            if (_id == null || envelope.Id != _id) return;

            _reportProblem($"The server refused \"{_requestType}\" ({error.Code}): {error.Message}");
            Finish(QueryState.Failed, null);
        }

        private void Finish(QueryState state, T result)
        {
            _id = null;
            Set(state, result);
        }

        private void Set(QueryState state, T result)
        {
            State = state;
            Result = result;
            Changed?.Invoke();
        }
    }
}
