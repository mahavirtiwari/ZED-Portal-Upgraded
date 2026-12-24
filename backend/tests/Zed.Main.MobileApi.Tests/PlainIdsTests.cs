using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Zed.Core.Data;
using Zed.Core.Mobile;

namespace Zed.Main.MobileApi.Tests;

/// <summary>2026-12-24: IDs and numbers in plain letters and digits (<see cref="PlainIds"/>); on a real database: IdCharactersDbTests.</summary>
public sealed class PlainIdsTests(MobileTestHost host) : IClassFixture<MobileTestHost>
{
    // The same cases as the apps' (mobile/packages/shared/__tests__/plainIds.test.tsx).
    [Theory]
    [InlineData("ZEDM00\u00b9\u00b2\u00b3\u2074\u2075\u2070", "ZEDM00123450")]
    [InlineData("ZEDM0\u2081\u2082\u2089", "ZEDM0129")]
    [InlineData("\uff3a\uff25\uff24\uff2d\uff10\uff11\uff0d\uff3f", "ZEDM01-_")]
    [InlineData("ZEDM\u2460\u2461\u24ea", "ZEDM120")]
    [InlineData("ZEDM\u0967\u0968\u0969", "ZEDM123")]
    [InlineData("\u09e7\u0be8\u0ae9", "123")]
    [InlineData("\u0661\u06f2", "12")]
    [InlineData("ZEDM\U0001d7cf\U0001d7d0", "ZEDM12")]
    [InlineData("UDYAM\u2013UP\u201400\u22121", "UDYAM-UP-00-1")]
    [InlineData("\ufeffZED\u200bM\u200d00\u200e1\u00ad\ufe0f", "ZEDM001")]
    [InlineData("Z\u1d31D\u1d39 \u00e9", "ZEDM e")]
    [InlineData("A\u00a0B\u00a0", "A B")]
    [InlineData(" zedm000123 ", "zedm000123")]
    [InlineData("", "")]
    public void Look_alikes_become_plain(string typed, string plain) => Assert.Equal(plain, PlainIds.Id(typed));

    [Fact]
    public void An_ID_letter_without_a_plain_form_matches_no_ID()
    {
        Assert.Equal("ZED?1", PlainIds.Id("ZED\u0393" + "1"));   // Greek Gamma: SQL Server would take it for G
        Assert.Equal("ZED\u0393" + "1", PlainIds.Of("ZED\u0393" + "1"));
        Assert.Equal("ZED\ud83d", PlainIds.Of("ZED\ud83d"));     // half of an emoji: no error
    }

    [Fact]
    public void Only_the_ID_and_number_fields_of_a_request_change()
    {
        var o = JsonNode.Parse("""
            {"zedId":"ZEDM00²","remarks":"5 m² नमस्ते","password":"p²","photos":[{"photoId":"a²","assigneeId":"ZEDSA⁵"}],
             "company":{"PanNo":"ＡＢＣ","name":"Unit²"},"userName":7,"mobile":null}
            """)!;
        PlainIds.InRequest(o);
        Assert.Equal("ZEDM002", (string?)o["zedId"]);
        Assert.Equal("5 m² नमस्ते", (string?)o["remarks"]);
        Assert.Equal("p²", (string?)o["password"]);
        Assert.Equal("a²", (string?)o["photos"]![0]!["photoId"]);
        Assert.Equal("ZEDSA5", (string?)o["photos"]![0]!["assigneeId"]);
        Assert.Equal("ABC", (string?)o["company"]!["PanNo"]);
        Assert.Equal("Unit²", (string?)o["company"]!["name"]);
        Assert.Equal(7, (int)o["userName"]!);
    }

    [Fact]
    public async Task Every_way_of_sending_an_ID_is_read_plain()
    {
        var client = host.CreateClient();
        async Task<string?> Unit(HttpContent? content, string query = "") =>
            JsonDocument.Parse(await (await client.PostAsync("/Probe/Echo" + query, content)).Content.ReadAsStringAsync()).RootElement.GetProperty("zedId").GetString();

        Assert.Equal("ZEDM002", await Unit(JsonContent.Create(new { ZEDID = "ZEDM00²" })));
        Assert.Equal("ZEDM002", await Unit(new FormUrlEncodedContent([new("zedId", "ZEDM00²")])));
        Assert.Equal("ZEDM002", await Unit(new MultipartFormDataContent { { new StringContent("ZEDM00\uff12"), "zedId" } }));
        Assert.Equal("ZEDM002", await Unit(null, "?zedId=ZEDM00%C2%B2"));
    }

    [Fact]
    public void A_picture_folder_has_a_plain_name()
    {
        var storage = host.Services.GetRequiredService<MobileStorage>();
        Assert.Equal(storage.Folder("Photos", "ZEDM002"), storage.Folder("Photos", "ZEDM00²"));
        Assert.Throws<UnsafePathException>(() => storage.Folder("Photos", "ZEDΓ"));
        Assert.Throws<UnsafePathException>(() => storage.Exists("a.jpg", "Photos", "मेरा"));
        Assert.Throws<UnsafePathException>(() => storage.Folder("Photos", null));
        Assert.False(ZedIds.IsUnitId("ZEDM००००१२"));
        Assert.True(ZedIds.IsUnitId("ZEDM000012"));
    }
}
