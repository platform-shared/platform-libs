namespace Style
{
    /// <summary>The C# style's rules: a namespace as a block, not file-scoped, and a statement without its braces.</summary>
    public static class Breaches
    {
        /// <summary>The sign of a value.</summary>
        /// <param name="value">Any number.</param>
        public static int Sign(int value)
        {
            if (value < 0)
                return -1;

            return 1;
        }
    }
}
