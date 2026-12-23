using System.Collections.Generic;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

/// <summary>
/// Writes the start of a VP9 key frame's uncompressed header, bit by bit as the VP9 specification lays it out, for
/// streams the encoder in this package cannot make. What follows the header is filler.
/// </summary>
internal static class Vp9HeaderBuilder
{
    public static byte[] KeyFrame(int profile, int width, int height, bool twelveBit, bool subsamplingX, bool subsamplingY)
    {
        List<int> bits = new List<int>();
        Put(bits, 2, 2);                   // frame_marker
        Put(bits, profile & 1, 1);         // profile_low_bit
        Put(bits, profile >> 1, 1);        // profile_high_bit
        if (profile == 3) Put(bits, 0, 1); // reserved_zero
        Put(bits, 0, 1);                   // show_existing_frame
        Put(bits, 0, 1);                   // frame_type: key frame
        Put(bits, 1, 1);                   // show_frame
        Put(bits, 0, 1);                   // error_resilient_mode
        Put(bits, 0x498342, 24);           // frame_sync_code
        if (profile >= 2) Put(bits, twelveBit ? 1 : 0, 1);
        Put(bits, 2, 3);                   // color_space: BT.709
        Put(bits, 0, 1);                   // color_range
        if ((profile & 1) == 1)
        {
            Put(bits, subsamplingX ? 1 : 0, 1);
            Put(bits, subsamplingY ? 1 : 0, 1);
            Put(bits, 0, 1);               // reserved_zero
        }

        Put(bits, width - 1, 16);
        Put(bits, height - 1, 16);

        byte[] packet = new byte[200];
        for (int i = 0; i < bits.Count; i++) packet[i / 8] |= (byte)(bits[i] << (7 - (i % 8)));
        for (int i = (bits.Count / 8) + 1; i < packet.Length; i++) packet[i] = 0x55;
        return packet;
    }

    private static void Put(List<int> bits, int value, int count)
    {
        for (int i = count - 1; i >= 0; i--) bits.Add((value >> i) & 1);
    }
}
