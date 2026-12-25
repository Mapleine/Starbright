namespace Starbright;

internal static class PromptRange
{
    public static (int Start, int Length, string Query) Get(string text, int start, int length)
    {
        if (text is null || start < 0 || length < 0 || start > text.Length - length)
            return (0, 0, string.Empty);

        int caret = start + length;
        int depth=0;
        foreach(char c in text.AsSpan(0,start))
            if(c is '(' or '{')depth++; else if(c is ')' or '}')depth=Math.Max(0,depth-1);
        if(depth!=0)return (0,0,"");
        int tokenStart, tokenEnd;

        if (length > 0)
        {
            tokenStart = start;
            tokenEnd = caret;
        }
        else
        {
            tokenStart = caret;
            while (tokenStart > 0 && !IsDelimiter(text[tokenStart - 1])) tokenStart--;
            tokenEnd = caret;
            while (tokenEnd < text.Length && !IsDelimiter(text[tokenEnd])) tokenEnd++;
        }

        for (int i = tokenStart; i < tokenEnd; i++)
        {
            char c = text[i];
            if (c == '(' || c == ')' || c == '{' || c == '}' || c == '|')
                return (0, 0, string.Empty);
        }

        int qStart = tokenStart;
        int qEnd = caret;
        while (qStart < qEnd && char.IsWhiteSpace(text[qStart])) qStart++;
        while (qEnd > qStart && char.IsWhiteSpace(text[qEnd - 1])) qEnd--;
        if (qEnd <= qStart) return (0, 0, string.Empty);

        int tStart = tokenStart;
        int tEnd = tokenEnd;
        while (tStart < tEnd && char.IsWhiteSpace(text[tStart])) tStart++;
        while (tEnd > tStart && char.IsWhiteSpace(text[tEnd - 1])) tEnd--;

        return (tStart, tEnd - tStart, text.Substring(qStart, qEnd - qStart));
    }

    private static bool IsDelimiter(char c) => c == ',' || c == '\r' || c == '\n';
}
