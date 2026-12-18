using Chess.Protocol;
using Chess.Protocol.Messages;
using Newtonsoft.Json.Linq;

namespace Chess.Server.Tests;

public class ProtocolCodecTests
{
    [Fact]
    public void Encode_WritesTypeIdAndPayload()
    {
        string json = ProtocolCodec.Encode(MessageTypes.Echo, "7", new EchoPayload { Text = "hello" });

        Assert.Equal("""{"type":"echo","id":"7","payload":{"text":"hello"}}""", json);
    }

    [Fact]
    public void Encode_WithoutIdOrPayload_OmitsIdAndWritesAnEmptyPayload()
    {
        Assert.Equal("""{"type":"pong","payload":{}}""", ProtocolCodec.Encode(MessageTypes.Pong));
    }

    [Fact]
    public void GameOver_WritesMissedOnlyWhenTrue()
    {
        var over = new GameOverPayload
        {
            MatchId = "m",
            Color = MatchColors.White,
            Result = GameResults.Draw,
            Reason = GameOverReasons.BothDisconnected,
            Clocks = new ClocksPayload { White = new PlayerClockPayload(), Black = new PlayerClockPayload() }
        };

        Assert.DoesNotContain("missed", ProtocolCodec.Encode(MessageTypes.GameOver, null, over));

        over.Missed = true;
        Assert.Contains("\"missed\":true", ProtocolCodec.Encode(MessageTypes.GameOver, null, over));
    }

    [Fact]
    public void GameOver_WritesTheEloOnlyWhenTheMatchWasRated()
    {
        var over = new GameOverPayload
        {
            MatchId = "m",
            Color = MatchColors.Black,
            Result = GameResults.White,
            Reason = GameOverReasons.Checkmate,
            Clocks = new ClocksPayload { White = new PlayerClockPayload(), Black = new PlayerClockPayload() }
        };

        string unrated = ProtocolCodec.Encode(MessageTypes.GameOver, null, over);
        Assert.Contains("\"color\":\"black\"", unrated);
        Assert.DoesNotContain("elo", unrated);

        over.Elo = new EloChangesPayload
        {
            White = new EloChangePayload { Before = 1200, After = 1216 },
            Black = new EloChangePayload { Before = 1200, After = 1184 }
        };
        Assert.Contains(
            """
            "elo":{"white":{"before":1200,"after":1216},"black":{"before":1200,"after":1184}}
            """,
            ProtocolCodec.Encode(MessageTypes.GameOver, null, over));
    }

    [Fact]
    public void Encode_DoesNotModifyTheEnvelope()
    {
        var envelope = new MessageEnvelope(MessageTypes.Echo, "1", new JObject { ["text"] = "a" });

        string first = ProtocolCodec.Encode(envelope);
        string second = ProtocolCodec.Encode(envelope);

        Assert.Equal(first, second);
        Assert.Equal("a", (string?)envelope.Payload["text"]);
    }

    [Fact]
    public void Error_RoundTrips()
    {
        var sent = new ErrorPayload { Code = ErrorCodes.UnknownType, Message = "No such type." };

        MessageEnvelope envelope = Decode(ProtocolCodec.Encode(MessageTypes.Error, "3", sent));

        Assert.Equal(MessageTypes.Error, envelope.Type);
        Assert.Equal("3", envelope.Id);
        Assert.True(ProtocolCodec.TryReadPayload(envelope, out ErrorPayload received));
        Assert.Equal(sent.Code, received.Code);
        Assert.Equal(sent.Message, received.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2026-11-28T13:25:00Z")]
    [InlineData("2026-11-28T13:25:00+01:00")]
    [InlineData("quotes \" backslash \\ newline \n")]
    [InlineData("ñ ♞ 😀")]
    public void Echo_TextRoundTripsUnchanged(string text)
    {
        string json = ProtocolCodec.Encode(MessageTypes.Echo, "1", new EchoPayload { Text = text });

        Assert.True(ProtocolCodec.TryReadPayload(Decode(json), out EchoPayload received));
        Assert.Equal(text, received.Text);
    }

    [Theory]
    [InlineData("""{"type":"ping"}""")]
    [InlineData("""{"type":"ping","payload":null}""")]
    [InlineData("""{"type":"ping","id":null,"payload":{}}""")]
    public void TryDecode_AcceptsAMissingOrNullIdAndPayload(string json)
    {
        MessageEnvelope envelope = Decode(json);

        Assert.Null(envelope.Id);
        Assert.Empty(envelope.Payload);
    }

    [Fact]
    public void TryDecode_KeepsAnUnknownTypeSoTheReceiverCanAnswerIt()
    {
        MessageEnvelope envelope = Decode("""{"type":"dance","id":"9"}""");

        Assert.Equal("dance", envelope.Type);
        Assert.Equal("9", envelope.Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("hello")]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{")]
    [InlineData("""{"type":"ping" """)]
    [InlineData("""{"type":"ping"} extra""")]
    [InlineData("""{"type":"ping"}{"type":"ping"}""")]
    [InlineData("{}")]
    [InlineData("""{"Type":"ping"}""")]
    [InlineData("""{"type":""}""")]
    [InlineData("""{"type":5}""")]
    [InlineData("""{"type":null}""")]
    [InlineData("""{"type":"ping","id":5}""")]
    [InlineData("""{"type":"ping","id":{}}""")]
    [InlineData("""{"type":"ping","payload":"text"}""")]
    [InlineData("""{"type":"ping","payload":[1]}""")]
    public void TryDecode_RejectsInvalidMessages(string? json)
    {
        bool decoded = ProtocolCodec.TryDecode(json, out MessageEnvelope envelope, out string error);

        Assert.False(decoded);
        Assert.Null(envelope);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void TryDecode_RejectsNestingBeyondTheLimit()
    {
        int levels = ProtocolCodec.MaxDepth + 1;
        string nested = new string('[', levels) + new string(']', levels);
        string json = "{\"type\":\"echo\",\"payload\":{\"text\":" + nested + "}}";

        Assert.False(ProtocolCodec.TryDecode(json, out _, out _));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"text":null}""")]
    [InlineData("""{"text":{}}""")]
    [InlineData("""{"text":[1]}""")]
    public void TryReadPayload_RejectsAMissingNullOrStructuredRequiredField(string payload)
    {
        MessageEnvelope envelope = Decode("{\"type\":\"echo\",\"payload\":" + payload + "}");

        Assert.False(ProtocolCodec.TryReadPayload(envelope, out EchoPayload received));
        Assert.Null(received);
    }

    [Fact]
    public void TryReadPayload_IgnoresUnknownFieldsAndTypeHints()
    {
        MessageEnvelope envelope = Decode(
            """{"type":"echo","payload":{"$type":"System.Version, System.Runtime","text":"a","extra":1}}""");

        Assert.True(ProtocolCodec.TryReadPayload(envelope, out EchoPayload received));
        Assert.Equal("a", received.Text);
    }

    private static MessageEnvelope Decode(string json)
    {
        bool decoded = ProtocolCodec.TryDecode(json, out MessageEnvelope envelope, out string error);
        Assert.True(decoded, error);
        return envelope;
    }
}
