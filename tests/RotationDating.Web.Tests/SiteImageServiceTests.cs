using RotationDating.Web.Services;

namespace RotationDating.Web.Tests;

public class SiteImageServiceTests
{
    [Theory]
    [InlineData("/uploads/site/abc.jpg", "/img/640/abc.jpg")]
    [InlineData("/uploads/site/abc.PNG", "/img/640/abc.PNG")]
    [InlineData("/uploads/site/anim.gif", "/uploads/site/anim.gif")]
    [InlineData("https://images.unsplash.com/photo.jpg", "https://images.unsplash.com/photo.jpg")]
    [InlineData("/uploads/site/../secret.jpg", "/uploads/site/../secret.jpg")]
    [InlineData(null, "")]
    public void Maps_uploaded_photos_to_small_copies(string? input, string expected)
    {
        Assert.Equal(expected, SiteImageService.Url(input, SiteImageService.Thumb));
    }
}
