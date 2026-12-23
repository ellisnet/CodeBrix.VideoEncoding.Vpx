using System;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoEncoding.Vpx.Tests;

public class VpxDecoderOptionsTests
{
    [Fact]
    public void the_default_limit_is_8192_by_8192() => new VpxDecoderOptions().FrameSizeLimit.Should().Be(67108864);

    [Theory]
    [InlineData(-1, 1, "Threads")]
    [InlineData(65, 1, "Threads")]
    [InlineData(0, 0, "FrameSizeLimit")]
    [InlineData(0, -5, "FrameSizeLimit")]
    public void Validate_refuses_values_out_of_range(int threads, long limit, string name)
    {
        //Arrange
        VpxDecoderOptions options = new VpxDecoderOptions { Threads = threads, FrameSizeLimit = limit };

        //Act
        Action act = () => options.Validate();

        //Assert
        act.Should().Throw<ArgumentOutOfRangeException>().Which.ParamName.Should().Be(name);
    }
}
