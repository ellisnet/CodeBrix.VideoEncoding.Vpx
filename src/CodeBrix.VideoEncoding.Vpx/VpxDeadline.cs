namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>How much time the encoder may take for a frame (<see cref="VpxEncoderOptions.Deadline" />).</summary>
public enum VpxDeadline
{
    /// <summary>For files: a good balance of quality and time.</summary>
    GoodQuality = 0,

    /// <summary>For live capture and calls: fast, and every frame's packet comes out of the call that encodes it.</summary>
    Realtime = 1,

    /// <summary>For files, when time does not matter: very slow.</summary>
    BestQuality = 2,
}
