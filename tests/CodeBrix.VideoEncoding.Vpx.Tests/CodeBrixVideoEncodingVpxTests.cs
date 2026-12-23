using System.Linq;
using CodeBrix.VideoProcessing.Core.Encoding;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

public class CodeBrixVideoEncodingVpxTests
{
    [Fact]
    public void Register_puts_both_factories_into_the_registry_once()
    {
        //Act
        CodeBrixVideoEncodingVpx.Register();
        CodeBrixVideoEncodingVpx.Register();

        //Assert
        CodeBrixVideoEncodingVpx.IsRegistered.Should().BeTrue();
        VideoEncoders.Get(VideoCodecIds.Vp8).Should().BeSameAs(CodeBrixVideoEncodingVpx.Vp8Factory);
        VideoEncoders.Get(VideoCodecIds.Vp9).Should().BeSameAs(CodeBrixVideoEncodingVpx.Vp9Factory);
        VideoEncoders.RegisteredFactories.Count(f => ReferenceEquals(f, CodeBrixVideoEncodingVpx.Vp9Factory)).Should().Be(1);
    }

    [Theory]
    [InlineData("vp8")]
    [InlineData("vp9")]
    public void the_registered_factories_create_working_encoders(string codec)
    {
        //Arrange
        CodeBrixVideoEncodingVpx.Register();

        //Act
        using IVideoEncoder encoder = VideoEncoders.Get(codec).Create(CodecRun.Request());
        int packets = CodecRun.EncodeAll(encoder, TestPicture.Sequence(encoder.Request.PixelLayout, 320, 180, 3)).Count;

        //Assert
        packets.Should().Be(3);
    }

    [Fact]
    public void the_native_library_is_available_and_reports_its_version()
    {
        //Act
        bool available = CodeBrixVideoEncodingVpx.IsNativeAvailable;

        //Assert
        available.Should().BeTrue();
        CodeBrixVideoEncodingVpx.NativeLoadError.Should().BeNull();
        CodeBrixVideoEncodingVpx.NativeLibraryVersion.Should().StartWith("v1.");
        CodeBrixVideoEncodingVpx.NativeLibraryPath.Should().Contain("codebrix_vpx");
    }

    [Fact]
    public void EnsureLoaded_can_be_called_again()
    {
        //Act
        CodeBrixVideoEncodingVpx.EnsureLoaded();
        CodeBrixVideoEncodingVpx.EnsureLoaded();

        //Assert
        CodeBrixVideoEncodingVpx.IsNativeAvailable.Should().BeTrue();
    }
}
