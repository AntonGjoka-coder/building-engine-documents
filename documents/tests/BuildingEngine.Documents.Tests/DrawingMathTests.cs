using BuildingEngine.Documents.Vectors;

namespace BuildingEngine.Documents.Tests;

public sealed class DrawingMathTests
{
    // From BluepriceAPI DrawingAnalysisTests.
    [Theory]
    [InlineData(0, 10, 20)]
    [InlineData(90, 822, 10)]
    [InlineData(180, 585, 822)]
    [InlineData(270, 20, 585)]
    public void Maps_pdf_points_to_the_displayed_page(int rotation, double expectedX, double expectedY)
    {
        // A point near the top-left of an A4 portrait page, before the page's clockwise /Rotate.
        var (x, y) = DrawingMath.ToPageFrame(10, 822, 0, 0, 595, 842, rotation);

        Assert.Equal(expectedX, x, 6);
        Assert.Equal(expectedY, y, 6);
    }
}
