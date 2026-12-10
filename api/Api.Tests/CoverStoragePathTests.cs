using CollectionsUltimate.Api.Accounts;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

public class CoverStoragePathTests
{
    private const string Id = "3f2c1a5e-0000-4000-8000-000000000001";

    [Theory]
    [InlineData("/uploads/covers/" + Id + "/a.jpg", "covers/" + Id + "/a.jpg")]
    [InlineData("/uploads/item-covers/" + Id + "/b.png", "item-covers/" + Id + "/b.png")]
    [InlineData("https://acct.blob.core.windows.net/covers/covers/" + Id + "/c.webp", "covers/" + Id + "/c.webp")]
    [InlineData("https://acct.blob.core.windows.net/covers/item-covers/" + Id + "/d.jpg?sv=1", "item-covers/" + Id + "/d.jpg")]
    public void Our_uploads_map_back_to_their_storage_path(string url, string expected)
        => Assert.Equal(expected, CoverStoragePath.FromUrl(url));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://covers.openlibrary.org/b/isbn/9780140449136-L.jpg")]
    [InlineData("https://books.google.com/books/content?id=abc&printsec=frontcover")]
    [InlineData("/uploads/covers/not-a-guid/a.jpg")]
    [InlineData("/uploads/other/" + Id + "/a.jpg")]
    [InlineData("covers/" + Id + "/a.jpg")]
    [InlineData("/uploads/covers/" + Id + "/..")]
    [InlineData("file:///etc/covers/" + Id + "/a.jpg")]
    public void Anything_else_is_left_alone(string? url)
        => Assert.Null(CoverStoragePath.FromUrl(url));
}
