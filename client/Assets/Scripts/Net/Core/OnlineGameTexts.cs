// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using Chess.Core;
using Chess.Protocol.Messages;

namespace ChessClient.Net
{
    /// <summary>What the player is told during an online game and when it ends.</summary>
    public static class OnlineGameTexts
    {
        public const string Starting = "Starting the game...";
        public const string LoadFailed = "Could not load\nthe game";
        public const string UpdateFailed = "Could not update\nthe game";
        public const string MoveRejected = "Move rejected";
        public const string YourMove = "Your move";
        public const string OpponentsMove = "Opponent's move";
        public const string Check = "Check!";

        public const string Resign = "Resign";
        public const string ResignQuestion = "Resign this game?";
        public const string KeepPlaying = "Keep playing";
        public const string BackToMenu = "Back to menu";
        public const string ViewBoard = "View board";

        public const string YouWin = "You win";
        public const string YouLose = "You lose";
        public const string Draw = "Draw";
        public const string GameOver = "Game over";

        /// <summary>The text beside the board.</summary>
        public static string Status(OnlineGame game)
        {
            if (game.Phase == OnlineGamePhase.None) return "";
            if (game.Phase == OnlineGamePhase.Over) return Lines(Title(game), Reason(game.Reason));
            if (game.Position == null) return game.IsStateInvalid ? LoadFailed : Starting;
            if (game.IsStateInvalid) return UpdateFailed;

            string text = game.Position.SideToMove == game.MyColor ? YourMove : OpponentsMove;
            if (game.Position.IsCheck) text = Lines(text, Check);
            return game.WasMoveRejected ? Lines(MoveRejected, text) : text;
        }

        /// <summary>How a finished game went for this player.</summary>
        public static string Title(OnlineGame game)
        {
            if (game.Result == GameResults.Draw) return Draw;
            if (game.Result != GameResults.White && game.Result != GameResults.Black) return GameOver;

            string mine = game.MyColor == PlayerColor.White ? GameResults.White : GameResults.Black;
            return game.Result == mine ? YouWin : YouLose;
        }

        /// <summary>Why the game ended. Empty for a reason this client does not know.</summary>
        public static string Reason(string reason)
        {
            switch (reason)
            {
                case GameOverReasons.Checkmate: return "Checkmate";
                case GameOverReasons.Stalemate: return "Stalemate";
                case GameOverReasons.ThreefoldRepetition: return "Threefold repetition";
                case GameOverReasons.FiftyMoves: return "50-move rule";
                case GameOverReasons.InsufficientMaterial: return "Insufficient material";
                case GameOverReasons.Timeout: return "Time ran out";
                case GameOverReasons.TimeoutInsufficientMaterial:
                    return "Time ran out, but checkmate\nwas not possible";
                case GameOverReasons.Resignation: return "Resignation";
                case GameOverReasons.DrawAgreement: return "Draw by agreement";
                default: return "";
            }
        }

        private static string Lines(string first, string second) =>
            string.IsNullOrEmpty(second) ? first : first + "\n" + second;
    }
}
