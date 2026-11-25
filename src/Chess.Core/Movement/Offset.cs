namespace Chess.Core.Movement
{
    /// <summary>A relative step on the board.</summary>
    public readonly struct Offset
    {
        public Offset(int files, int ranks)
        {
            Files = files;
            Ranks = ranks;
        }

        public int Files { get; }

        public int Ranks { get; }
    }
}
