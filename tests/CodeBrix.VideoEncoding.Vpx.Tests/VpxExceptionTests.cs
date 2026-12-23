using System;
using CodeBrix.VideoEncoding.Vpx.Interop;
using CodeBrix.VideoProcessing.Core.Encoding;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

public class VpxExceptionTests
{
    [Fact]
    public void every_constructor_leaves_a_native_message()
    {
        //Act
        VpxException[] all =
        {
            new VpxException(),
            new VpxException("m"),
            new VpxException("m", new InvalidOperationException()),
            new VpxException("m", VpxError.CorruptData),
            new VpxException("m", VpxError.CorruptData, -7, null),
        };

        //Assert
        all.Should().OnlyContain(e => e.NativeMessage == string.Empty);
        all[4].NativeCode.Should().Be(-7);
        all[4].Error.Should().Be(VpxError.CorruptData);
        all[2].InnerException.Should().BeOfType<InvalidOperationException>();
    }

    [Fact]
    public void it_is_a_VideoEncodingException() => new VpxException().Should().BeAssignableTo<VideoEncodingException>();

    [Theory]
    [InlineData(-1, VpxError.InvalidArgument)]
    [InlineData(-2, VpxError.OutOfMemory)]
    [InlineData(-3, VpxError.InvalidState)]
    [InlineData(-4, VpxError.UnsupportedSettings)]
    [InlineData(-5, VpxError.BufferTooSmall)]
    [InlineData(-6, VpxError.CodecFault)]
    [InlineData(-7, VpxError.CorruptData)]
    [InlineData(-8, VpxError.FrameTooLarge)]
    [InlineData(-9, VpxError.UnsupportedBitstream)]
    [InlineData(-10, VpxError.NeedsKeyFrame)]
    [InlineData(-11, VpxError.Unknown)]
    public void Failure_translates_the_native_code(int code, VpxError expected)
    {
        //Act
        VpxException failure = VpxResult.Failure(code, "Doing it", "native words");

        //Assert
        failure.Error.Should().Be(expected);
        failure.NativeCode.Should().Be(code);
        failure.Message.Should().StartWith("Doing it failed: ");
        failure.Message.Should().Contain("native words");
    }
}
