namespace Composa.IO;

internal static class BoundedCopy
{
    /// <summary>Copies a stream that may unpack without end, and says whether it ended within <paramref name="limit"/> bytes.</summary>
    public static bool CopyAtMost(this Stream from, Stream to, long limit)
    {
        var buffer = new byte[1 << 16];
        int read;
        while ((read = from.Read(buffer)) > 0)
        {
            if ((limit -= read) < 0) return false;
            to.Write(buffer, 0, read);
        }
        return true;
    }
}
