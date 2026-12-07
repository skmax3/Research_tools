// 暗号とペアリングコードの確認（GitHub Actions で実行: dotnet run --project win-clipboard.Tests）
// 固定の値は、iPhone 用ページ（clip-send/test/crypto-vector.mjs）と、サーバー（clip-relay/test/quick.mjs）が作ったもの。
// Mac（Swift）のテストと同じ値で、どの実装でも同じ結果になることを確かめる。
using System.Security.Cryptography;
using System.Text;
using ClipShelfWin;

var failed = 0;

void Check(string name, string got, string want)
{
    if (got == want)
    {
        Console.WriteLine("PASS " + name);
    }
    else
    {
        failed++;
        Console.WriteLine($"FAIL {name}\n  got:  {got}\n  want: {want}");
    }
}

string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
bool Throws(Action action)
{
    try { action(); return false; }
    catch (Exception) { return true; }
}

// ---- 端末で暗号化する方式（方式 1）----
const string vecSecret = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8";
const string vecRoom = "yPw6bue3EVsxQB8TPGB-HA";
const string vecMeta = "{\"k\":\"text\",\"name\":\"\",\"mime\":\"text/plain\"}";
const string vecBody = "こんにちは, clip!";
const string vecNonceHex = "000102030405060708090a0b";
const string vecSealedHex = "01000102030405060708090a0b7715f50bcb4cd950d51bc4cdda6bd8f671145bf5a1efd5a27a1f2991c52b183940310f6d6bdf7fbbd1ead04782c961d91c8e7215a0805ac880c782d5e23ab38677bdb2f863b8c33e4f067c0818ed497221987d2f";

var keys = SyncCrypto.Derive(vecSecret);
Check("部屋ID", keys.Room, vecRoom);
var sealedBytes = SyncCrypto.Seal(keys, Encoding.UTF8.GetBytes(vecMeta), Encoding.UTF8.GetBytes(vecBody), Convert.FromHexString(vecNonceHex));
Check("暗号文が Web 版・Mac 版と一致", Hex(sealedBytes), vecSealedHex);

var opened = SyncCrypto.Open(keys, Convert.FromHexString(vecSealedHex));
Check("Web 版の暗号文を復号（本体）", Encoding.UTF8.GetString(opened.Body), vecBody);
Check("Web 版の暗号文を復号（種類）", opened.Kind, "text");

// 動画の小分け（Web 版が作った固定の値）
const string vecVideoHex = "01000102030405060708090a0b7715f57dcb4cd950d51bc6c1c67a95f87f5854f9a9a8cdba7a522591dc725f37587e126576896ae9cbe2dd4ccf9bef28bb4fdca42a65d311235650667e22a6d32cecfbb874d98039abf131cd01a8dbf77e7bb70ddeeb45d652ff9841c1975cd812504723dc8f612f526b97006c8aaf6c9c1075615618e5ba1e";
var vp = SyncCrypto.Open(keys, Convert.FromHexString(vecVideoHex));
Check("動画: 種類", vp.Kind, "video");
Check("動画: 名前", vp.Name, "a.mp4");
Check("動画: 形式", vp.Mime, "video/mp4");
Check("動画: ID", vp.Id, "0123456789abcdef");
Check("動画: 何番目か", vp.Index.ToString(), "1");
Check("動画: 全部で何個か", vp.Count.ToString(), "3");
Check("動画: 本体", Hex(vp.Body), "010203040506070809");
var vp2 = SyncCrypto.Open(keys, SyncCrypto.SealVideoPart(keys, "引用\"符.mp4", "video/mp4", "fedcba9876543210", 2, 5, 123456789L, new byte[] { 9, 8, 7 }));
Check("動画: 往復（ID）", vp2.Id, "fedcba9876543210");
Check("動画: 往復（番号と個数）", $"{vp2.Index}/{vp2.Count}", "2/5");
Check("動画: 往復（名前）", vp2.Name, "引用\"符.mp4");
Check("動画: 往復（本体）", Hex(vp2.Body), "090807");
Check("動画: 動画でないものの個数は 1", opened.Count.ToString(), "1");

var a = SyncCrypto.Seal(keys, "image", "a.jpg", "image/jpeg", new byte[] { 1, 2, 3, 255 });
var b = SyncCrypto.Seal(keys, "image", "a.jpg", "image/jpeg", new byte[] { 1, 2, 3, 255 });
Check("nonce は毎回違う", (Hex(a) == Hex(b)).ToString(), "False");
var back = SyncCrypto.Open(keys, a);
Check("往復（本体）", Hex(back.Body), "010203ff");
Check("往復（名前）", back.Name, "a.jpg");
Check("往復（種類）", back.Mime, "image/jpeg");

var tampered = Convert.FromHexString(vecSealedHex);
tampered[^1] ^= 1;
Check("改ざんは復号できない", Throws(() => SyncCrypto.Open(keys, tampered)).ToString(), "True");
var other = SyncCrypto.Derive(SyncCrypto.NewSecret());
Check("別の鍵では復号できない", Throws(() => SyncCrypto.Open(other, Convert.FromHexString(vecSealedHex))).ToString(), "True");
Check("別の秘密は別の部屋ID", (other.Room == keys.Room).ToString(), "False");
Check("部屋IDは22文字", keys.Room.Length.ToString(), "22");
Check("短い秘密は拒否", Throws(() => SyncCrypto.Derive("short")).ToString(), "True");

// 大きいデータ（3MB）
var big = new byte[3 * 1024 * 1024 + 5];
for (var i = 0; i < big.Length; i++) big[i] = (byte)(i * 7);
var bigBack = SyncCrypto.Open(keys, SyncCrypto.Seal(keys, "image", "big.png", "image/png", big));
Check("3MBの往復", bigBack.Body.AsSpan().SequenceEqual(big).ToString(), "True");

// ---- 高速モード（方式 2。サーバーのコードが作った暗号文）----
const string quickPrivateHex = "0102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f20";
const string quickPublicHex = "04515c3d6eb9e396b904d3feca7f54fdcd0cc1e997bf375dca515ad0a6c3b4035f4536be3a50f318fbf9a5475902a221502bef0d57e08c53b2cc0a56f17d9f9354";
const string quickBody = "ショートカット, quick!";
const string quickSealedHex = "02045142f48a7c80caf47544a428fc57d272a6c678ad5e93ffcba36666a99639e51dd1bdb6fb598144567a2657e8ff3619fbaa0cd2a040c19ab22af910c705a757ba32333435363738393a3b3c3dafe2cdb9a9657b9efb6f60e5d0be037c5a235c218b07897ef820877373b1c402aa78749039c8e032ffd4057a61316f031e1579d2b31fc6b42a4c544403be5582d43be73117746ed28afef4306d031f17d75de7fc475332a76b2fdb";

var quickKey = Convert.FromHexString(quickPublicHex).Concat(Convert.FromHexString(quickPrivateHex)).ToArray();  // 04‖X‖Y‖D
var quickOpened = SyncCrypto.OpenQuick(quickKey, Convert.FromHexString(quickSealedHex));
Check("quick: サーバーが作った暗号文を復号（本体）", Encoding.UTF8.GetString(quickOpened.Body), quickBody);
Check("quick: 復号（種類）", quickOpened.Kind, "text");

var quickBad = Convert.FromHexString(quickSealedHex);
quickBad[^1] ^= 1;
Check("quick: 改ざんは復号できない", Throws(() => SyncCrypto.OpenQuick(quickKey, quickBad)).ToString(), "True");

var wrongKey = new byte[97];
using (var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256))
{
    var p = ecdh.ExportParameters(true);
    wrongKey[0] = 4;
    p.Q.X!.CopyTo(wrongKey, 1);
    p.Q.Y!.CopyTo(wrongKey, 33);
    p.D!.CopyTo(wrongKey, 65);
}
Check("quick: 別の鍵では復号できない", Throws(() => SyncCrypto.OpenQuick(wrongKey, Convert.FromHexString(quickSealedHex))).ToString(), "True");
Check("quick: 形式の違う鍵は拒否", Throws(() => SyncCrypto.OpenQuick(new byte[10], Convert.FromHexString(quickSealedHex))).ToString(), "True");

// ---- ペアリングコード ----
var quickCode = SyncCrypto.Base64Url(quickKey);
var full = PairInfo.Parse($"k={vecSecret}&s=https%3A%2F%2Fexample.workers.dev&q={quickCode}");
Check("コード: 秘密", full?.Secret ?? "", vecSecret);
Check("コード: 中継サーバー", full?.Relay ?? "", "https://example.workers.dev");
Check("コード: 高速モードの鍵", full?.Quick ?? "", quickCode);

var url = PairInfo.Parse($"https://skmax3.github.io/Research_tools/clip-send/#k={vecSecret}&s=https%3A%2F%2Ffwr-clip.fwrtools.workers.dev");
Check("iPhone 用コード（アドレス全体）: 秘密", url?.Secret ?? "", vecSecret);
Check("iPhone 用コード: 高速モードの鍵なし", url?.Quick ?? "x", "");
Check("秘密だけでも読める（中継は既定）", PairInfo.Parse("  " + vecSecret + "\n")?.Relay ?? "", PairInfo.DefaultRelay);
Check("ホスト名だけの中継は https を補う", PairInfo.Parse($"k={vecSecret}&s=relay.example.com")?.Relay ?? "", "https://relay.example.com");
Check("形の違う高速モードの鍵は無視する", PairInfo.Parse($"k={vecSecret}&q=AAAA")?.Quick ?? "x", "");
var link = PairInfo.Link(vecSecret, "https://fwr-clip.fwrtools.workers.dev", quickCode);
Check("リンク: 形（Web 版・Android 版と同じ）", link,
    $"https://skmax3.github.io/Research_tools/clip-send/#k={vecSecret}&s=https%3A%2F%2Ffwr-clip.fwrtools.workers.dev&q={quickCode}");
Check("リンク: 往復（高速モードの鍵）", PairInfo.Parse("LINE で届いた文: " + link)?.Quick ?? "", quickCode);
Check("リンク: 高速モードの鍵なし", PairInfo.Link(vecSecret, PairInfo.DefaultRelay, "").EndsWith("workers.dev").ToString(), "True");
Check("新しく始める: 秘密は43文字", PairInfo.Fresh().Secret.Length.ToString(), "43");
// 動画の小分け（VideoParts）
Check("動画: 12MB は 2 個", VideoParts.PartCount(12L * 1024 * 1024).ToString(), "2");
Check("動画: 12MB + 1 は 3 個", VideoParts.PartCount(12L * 1024 * 1024 + 1).ToString(), "3");
Check("動画: 64MB は 11 個（受け取れる個数に収まる）", VideoParts.PartCount(VideoParts.MaxBytes).ToString(), "11");
Check("動画: 空は 1 個", VideoParts.PartCount(0).ToString(), "1");
Check("動画: ID は 16 桁の 16 進数", string.Join(",", new[] { "0123456789abcdef", "0123456789ABCDEF", "../../etc/passwd", "0123", "" }.Select(VideoParts.IsValidId)),
    "True,False,False,False,False");
Check("動画: 作った ID は正しい形", VideoParts.IsValidId(VideoParts.NewId()).ToString(), "True");
Check("動画: 名前から区切りを除く", VideoParts.SafeName("../../a/b:c.mp4"), "_.._a_b_c.mp4");
Check("動画: 名前の先頭のドットは除く", VideoParts.SafeName("..hidden.mov"), "hidden.mov");
Check("動画: 名前が空なら既定", VideoParts.SafeName("  "), "動画.mp4");
Check("動画: 長い名前は縮めて拡張子を残す", VideoParts.SafeName(new string('あ', 300) + ".mp4").EndsWith(".mp4").ToString(), "True");
Check("動画: 拡張子がなければ形式から付ける", VideoParts.WithExtension("clip", "video/quicktime") + "," + VideoParts.WithExtension("clip", "video/mp4")
    + "," + VideoParts.WithExtension("a.MOV", "video/mp4"), "clip.mov,clip.mp4,a.MOV");
Check("動画: 拡張子から形式", string.Join(",", new[] { "a.mp4", "b.MOV", "c.webm", "d.txt" }.Select(f => VideoParts.MimeOf(f) ?? "なし")),
    "video/mp4,video/quicktime,video/webm,なし");
{
    var root = Path.Combine(Path.GetTempPath(), "vp-test-" + Guid.NewGuid());
    try
    {
        var id = "0123456789abcdef";
        Check("動画: 最初の 1 つ（順不同）", VideoParts.Store(root, id, 2, 3, new byte[] { 6 }).ToString(), "False");
        Check("動画: 同じ番号が重なっても数えない", VideoParts.Store(root, id, 2, 3, new byte[] { 6 }).ToString(), "False");
        Check("動画: 個数が食い違うものは無視", VideoParts.Store(root, id, 1, 4, new byte[] { 4, 5 }).ToString(), "False");
        Check("動画: 範囲外の番号は無視", VideoParts.Store(root, id, 3, 3, new byte[] { 1 }).ToString(), "False");
        Check("動画: 不正な ID は無視", VideoParts.Store(root, "../x", 0, 3, new byte[] { 1 }).ToString(), "False");
        Check("動画: 2 つ目", VideoParts.Store(root, id, 0, 3, new byte[] { 1, 2, 3 }).ToString(), "False");
        Check("動画: 全部そろったら true", VideoParts.Store(root, id, 1, 3, new byte[] { 4, 5 }).ToString(), "True");
        var dest = Path.Combine(root, "out", "動画.mp4");
        Check("動画: つなぐ", VideoParts.Assemble(root, id, 3, dest).ToString(), "True");
        Check("動画: 番号順につながっている", Hex(File.ReadAllBytes(dest)), "010203040506");
        Check("動画: つないだら、置いてあった分は消える", Directory.Exists(Path.Combine(root, id)).ToString(), "False");
        Check("動画: 足りないままつなぐと失敗", VideoParts.Assemble(root, id, 3, Path.Combine(root, "x.mp4")).ToString(), "False");
        VideoParts.Store(root, "fedcba9876543210", 0, 2, new byte[] { 1 });
        VideoParts.RemoveStale(root, TimeSpan.FromSeconds(-1));
        Check("動画: 古い途中のものは消える", Directory.Exists(Path.Combine(root, "fedcba9876543210")).ToString(), "False");
    }
    finally
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
}
Check("でたらめは拒否", (PairInfo.Parse("でたらめ") is null).ToString(), "True");
Check("空は拒否", (PairInfo.Parse("") is null).ToString(), "True");
Check("短い秘密は拒否", (PairInfo.Parse("k=short") is null).ToString(), "True");

// ---- clipshelf:// の読み取り ----
var dl = DeepLink.Parse("clipshelf://open?kind=image");
Check("open+kind", $"{dl?.Action}/{dl?.Kind}/{dl?.NeedsPermission}", "open/image/False");
dl = DeepLink.Parse("clipshelf://paste?n=2");
Check("paste n=2", $"{dl?.Action}/{dl?.N}/{dl?.NeedsPermission}", "paste/2/True");
Check("paste n 範囲外は 1", DeepLink.Parse("clipshelf://paste?n=12")?.N.ToString() ?? "", "1");
Check("pause state", DeepLink.Parse("clipshelf://pause?state=off")?.State ?? "", "off");
Check("末尾スラッシュ・大文字", DeepLink.Parse("CLIPSHELF://Send/")?.Action ?? "", "send");
Check("知らない操作は拒否", (DeepLink.Parse("clipshelf://format") is null).ToString(), "True");
Check("別のスキームは拒否", (DeepLink.Parse("https://example.com") is null).ToString(), "True");
Check("知らない kind は無視", DeepLink.Parse("clipshelf://open?kind=zzz")?.Kind ?? "なし", "なし");

// ---- スニペット ----
{
    var root = Path.Combine(Path.GetTempPath(), "clipshelf-snip-" + Guid.NewGuid().ToString("N"));
    try
    {
        var file = Path.Combine(root, "snippets.json");
        var store = new SnippetStore(file);
        store.Load();
        Check("最初は空", store.Items.Count.ToString(), "0");
        var hello = store.Add("b あいさつ", "よろしくお願いします。");
        store.Add("", "\n  最初の行が名前になる\n2行目");
        store.Add("a 署名", "研究室\n名前");
        var again = new SnippetStore(file);
        again.Load();
        Check("保存して読み直せる", again.Items.Count.ToString(), "3");
        Check("名前の順に並ぶ", again.Items[0].Title, "a 署名");
        Check("名前が空なら最初の行", again.Items.Any(s => s.Title == "最初の行が名前になる").ToString(), "True");
        again.Update(hello.Id, "b 変更後", "新しい本文");
        again.Delete(new[] { again.Items[0].Id });
        var third = new SnippetStore(file);
        third.Load();
        Check("編集と削除が残る", string.Join(",", third.Items.Where(s => s.Id == hello.Id).Select(s => s.Title + "=" + s.Text)) + "/" + third.Items.Count, "b 変更後=新しい本文/2");
        File.WriteAllText(file, "こわれた中身");
        var broken = new SnippetStore(file);
        broken.Load();
        Check("壊れたファイルは別名で残す", (broken.Items.Count == 0 && File.Exists(file + ".broken")).ToString(), "True");
        Check("kind=snippet を読める", DeepLink.Parse("clipshelf://open?kind=snippet")?.Kind ?? "", "snippet");
    }
    finally
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }
}

if (failed > 0)
{
    Console.WriteLine($"{failed} 件失敗");
    return 1;
}
Console.WriteLine("すべて成功");
return 0;
