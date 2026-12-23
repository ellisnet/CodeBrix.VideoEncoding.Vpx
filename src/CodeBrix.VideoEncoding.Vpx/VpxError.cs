namespace CodeBrix.VideoEncoding.Vpx;

/// <summary>Why a <see cref="VpxException" /> was thrown.</summary>
public enum VpxError
{
    /// <summary>The cause is not one this package names; read the message.</summary>
    Unknown = 0,

    /// <summary>The native library could not be loaded, or it is not the one this package was built with.</summary>
    NativeLibrary = 1,

    /// <summary>The native library refused an argument.</summary>
    InvalidArgument = 2,

    /// <summary>The native library ran out of memory.</summary>
    OutOfMemory = 3,

    /// <summary>The call is not valid in the current state of the encoder or decoder.</summary>
    InvalidState = 4,

    /// <summary>The encoder refused this combination of settings.</summary>
    UnsupportedSettings = 5,

    /// <summary>A destination buffer was too small.</summary>
    BufferTooSmall = 6,

    /// <summary>The native codec failed for another reason.</summary>
    CodecFault = 7,

    /// <summary>Decoder: the packet is damaged, truncated, or not of the codec the decoder was created for.</summary>
    CorruptData = 8,

    /// <summary>Decoder: the picture is larger than <see cref="VpxDecoderOptions.FrameSizeLimit" /> or the codec's largest size.</summary>
    FrameTooLarge = 9,

    /// <summary>Decoder: the stream is valid but not decodable here: VP9 with 10 or 12 bits per sample, or with 4:4:0 chroma.</summary>
    UnsupportedBitstream = 10,

    /// <summary>Decoder: decoding can only start, or start again after an error, at a key frame.</summary>
    NeedsKeyFrame = 11,
}
