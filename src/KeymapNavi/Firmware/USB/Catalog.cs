using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace KeymapNavi.Firmware.USB;

internal record Release(Version Version, Uri Url)
{
    const string Page = "https://www.keychron.com/pages/firmware-and-json-files-of-the-keychron-qmk-k-pro-and-k-max-series-keyboards";
    const string Directory = "https://cdn.shopify.com/s/files/1/0059/0630/1017/files/";
    static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(25),
        MaxResponseContentBufferSize = 12 * 1024 * 1024,
        DefaultRequestHeaders = { { "User-Agent", "KeymapNavi" } }
    };

    public bool IsNewerThan(Version current) => Version > current;

    public static async Task<Release> LatestAsync(bool rgb) =>
        Parse(await Client.GetStringAsync(Page), rgb);

    internal static Release Parse(string html, bool rgb)
    {
        string variant = rgb ? "rgb" : "white";
        string label = rgb ? "RGB" : "White Backlit";
        // 同じページに ANSI、ISO、JIS が混在する。リンクの表記とファイル名を両方照合する。
        var links = Regex.Matches(html, @"<a\s[^>]*?\bhref=""([^""]+)""[^>]*>\s*(?:<span[^>]*>)?\s*Download K1 Max JIS " +
            label + @" Version Firmware\s*(?:</span>)?\s*</a>", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));
        var releases = new List<Release>();
        foreach (Match link in links)
        {
            string url = WebUtility.HtmlDecode(link.Groups[1].Value);
            var match = Regex.Match(url, "^" + Regex.Escape(Directory) +
                $"k1_max_jis_{variant}_" + @"v([0-9]+\.[0-9]+\.[0-9]+)(?:_[0-9]+)?\.bin(?:\?v=[0-9]+)?$", RegexOptions.IgnoreCase);
            if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var version))
                throw new IOException("公式の配布ファイルの機種と版を確認できません。");
            releases.Add(new(version, new Uri(url)));
        }
        return releases.MaxBy(r => r.Version) ?? throw new IOException("Keychron 公式ページに対応する配布情報が見つかりません。");
    }

    public async Task<byte[]> DownloadAsync(int productId)
    {
        byte[] image = await Client.GetByteArrayAsync(Url);
        Validate(image, productId);
        return image;
    }

    internal static void Validate(ReadOnlySpan<byte> image, int productId)
    {
        // K1 Max の Cortex-M ベクタと USB デバイス記述子を確認する。
        ReadOnlySpan<byte> descriptor = [18, 1, 0, 2, 0, 0, 0, 64, 0x34, 0x34,
            (byte)productId, (byte)(productId >> 8)];
        if (image.Length is < 32768 or > 262144 || image[3] != 0x20 ||
            image[7] != 8 || (image[4] & 1) == 0 || image.IndexOf(descriptor) < 0)
            throw new IOException("公式ファイルの形式または製品IDが接続機器と一致しません。書き込みを中止しました。");
    }
}
