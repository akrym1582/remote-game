public class LinuxCaptureTests
{
    // Simulate FFmpeg / flvmux with one SPS, one PPS, and arbitrary video tags.
    static LinuxCapture StreamWith(int lengthSize, params string[] tags)
    {
        var data = new MemoryStream();
        data.Write(Convert.FromHexString("464C5601010000000900000000"));
        void Add(string hex)
        {
            byte[] tag = Convert.FromHexString(hex);
            data.Write([9, 0, 0, (byte)tag.Length, 0, 0, 0, 0, 0, 0, 0]);
            data.Write(tag);
            data.Write([0, 0, 0, (byte)(tag.Length + 11)]);
        }
        Add($"17000000000142E01F{252 + lengthSize - 1:X2}E1000267110100026822");
        foreach (var tag in tags) Add(tag);
        data.Position = 0;
        return new LinuxCapture(data);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(2)]
    [InlineData(1)]
    public async Task KeyAndDeltaUseExactPacketBoundaries(int lengthSize)
    {
        string size = "02".PadLeft(2 * lengthSize, '0');
        using var source = StreamWith(lengthSize, $"1701000000{size}6544{size}6555", $"2701000000{size}4166");
        var (key, isKey) = await source.Next(default);
        Assert.True(isKey);
        Wire.WriteHeader(key.Span, 1, 1, 1, 1, 16666, true);
        Assert.Equal(Wire.Pack(1, 1, 1, 1, 16666, true,
            Convert.FromHexString("000000016711000000016822000000016544000000016555")), key.ToArray());
        var (delta, nextKey) = await source.Next(default);
        Assert.False(nextKey);
        Wire.WriteHeader(delta.Span, 1, 1, 2, 2, 16666, false);
        Assert.Equal(Wire.Pack(1, 1, 2, 2, 16666, false, Convert.FromHexString("000000014166")), delta.ToArray());
    }

    [Theory]
    [InlineData("000000")]
    [InlineData("00000000")]
    [InlineData("FFFFFFFF")]
    [InlineData("0000000265")]
    [InlineData("000000016500")]
    public async Task RejectBrokenNalLengths(string fragment)
    {
        using var source = StreamWith(4, "1701000000" + fragment);
        await Assert.ThrowsAsync<InvalidDataException>(() => source.Next(default));
    }
}
