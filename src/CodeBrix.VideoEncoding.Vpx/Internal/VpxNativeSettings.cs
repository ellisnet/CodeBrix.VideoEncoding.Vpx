using System.Collections.Generic;

namespace CodeBrix.VideoEncoding.Vpx.Internal;

/// <summary>
/// Everything the native encoder is created and configured with, worked out from a request and options before any
/// native call: the create arguments, and the options in the order they are set.
/// </summary>
internal sealed class VpxNativeSettings
{
    /// <summary>The codec.</summary>
    public VpxCodec Codec { get; set; }

    /// <summary>Width in pixels.</summary>
    public int Width { get; set; }

    /// <summary>Height in pixels.</summary>
    public int Height { get; set; }

    /// <summary>A <c>CBV_LAYOUT_*</c> value.</summary>
    public int Layout { get; set; }

    /// <summary>The pts unit's numerator in seconds (the frame rate's denominator).</summary>
    public int TimebaseNumerator { get; set; }

    /// <summary>The pts unit's denominator (the frame rate's numerator).</summary>
    public int TimebaseDenominator { get; set; }

    /// <summary>A <c>CBV_DEADLINE_*</c> value.</summary>
    public int Deadline { get; set; }

    /// <summary>The width of a chroma row in samples.</summary>
    public int ChromaWidth => Layout == VpxConstants.LayoutI444 ? Width : (Width + 1) / 2;

    /// <summary>The number of chroma rows.</summary>
    public int ChromaHeight => Layout == VpxConstants.LayoutI420 ? (Height + 1) / 2 : Height;

    /// <summary>The <c>CBV_OPT_*</c> options, in the order they are set.</summary>
    public List<KeyValuePair<int, int>> Options { get; } = new List<KeyValuePair<int, int>>();

    /// <summary>Adds an option.</summary>
    /// <param name="option">The <c>CBV_OPT_*</c> id.</param>
    /// <param name="value">The value.</param>
    public void Add(int option, int value) => Options.Add(new KeyValuePair<int, int>(option, value));

    /// <summary>Adds an option unless its value is null.</summary>
    /// <param name="option">The <c>CBV_OPT_*</c> id.</param>
    /// <param name="value">The value, or null.</param>
    public void AddIfSet(int option, int? value)
    {
        if (value.HasValue) Add(option, value.Value);
    }

    /// <summary>Looks an option up.</summary>
    /// <param name="option">The <c>CBV_OPT_*</c> id.</param>
    /// <returns>The value set, or null.</returns>
    public int? Find(int option)
    {
        foreach (KeyValuePair<int, int> entry in Options)
        {
            if (entry.Key == option) return entry.Value;
        }

        return null;
    }
}
