using Suite.Core;

namespace Suite.Tests;

public sealed class AdidasFabricTests
{
    [Theory]
    [InlineData(36, false)]   // body (plain knit)
    [InlineData(73, true)]    // shoulder-yoke holes
    [InlineData(108, true)]   // underarm dimple mesh (the armpit dimples, 2026-12-23)
    [InlineData(144, false)]  // ribs
    [InlineData(255, false)]  // logos
    public void Dot_layers_are_the_yoke_and_the_underarm(int value, bool dots) => Assert.Equal(dots, AdidasFabric.IsDotZone(value, 36));

    [Fact]
    public void Dots_become_plain_body_fabric_and_nothing_else_changes()
    {
        var px = new byte[100 * 4];
        for (int i = 0; i < 100; i++) { px[i * 4] = (byte)i; px[i * 4 + 3] = (byte)(i < 60 ? 36 : i < 70 ? 73 : i < 80 ? 108 : i < 90 ? 144 : 255); }
        var map = new Rgba(10, 10, px);
        Assert.Equal(0.2, AdidasFabric.DotShare(map), 3);
        var fixedMap = AdidasFabric.WithoutDots(map, out int changed);
        Assert.Equal(20, changed);
        Assert.Equal(0, AdidasFabric.DotShare(fixedMap));
        for (int i = 0; i < 100; i++)
        {
            Assert.Equal(px[i * 4], fixedMap.Pixels[i * 4]);
            Assert.Equal(i is >= 60 and < 80 ? 36 : px[i * 4 + 3], fixedMap.Pixels[i * 4 + 3]);
        }
    }
}
