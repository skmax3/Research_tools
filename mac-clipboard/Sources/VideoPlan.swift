import Foundation

/// 動画を送る前に、軽くするかどうか・どう軽くするかを決める。Foundation だけで書いてあり、GitHub Actions で単体テストする。
/// 考え方は iPhone 用のページ（clip-send/video.js）と同じ: 解像度・コマ数は変えず、ビットレートだけを画質が落ちにくい水準まで下げる。
/// HDR や、音声が AAC 以外のもの、すでに軽いものは、そのまま送る。
enum VideoPlan {
    /// 画質を保つための、1 画素・1 コマあたりのビット数。H.264 は 0.12（1080p30 で約 7.5Mbps）、HEVC は同じ画質が 7 割ほどで済むので 0.085（約 5.3Mbps）
    static let bppAVC = 0.12
    static let bppHEVC = 0.085
    /// 送れる大きさ（64MB）に余裕を持たせた上限
    static let maxOut = 60 * 1024 * 1024
    /// これ未満には下げない（bps）
    static let minBitrate = 300_000.0

    struct Input {
        var width: Double
        var height: Double
        var fps: Double
        /// 秒
        var duration: Double
        /// 元の映像のビットレート（bps）
        var srcVideoBitrate: Double
        /// 音声の大きさ（バイト。音声なしは 0）
        var audioBytes: Double
        /// 元のファイルの大きさ（バイト）
        var fileSize: Double
        var isHEVC: Bool
        var isHDR: Bool
        /// 音声が、ない（nil）・AAC（true）・AAC 以外（false）
        var audioIsAAC: Bool?
    }

    enum Decision: Equatable {
        case skip(String)
        /// hevc: HEVC で作り直す（元が HEVC のとき）。false なら H.264。bitrate は映像の目標（bps）
        case compress(hevc: Bool, bitrate: Int)
    }

    static func decide(_ i: Input) -> Decision {
        guard i.width > 0, i.height > 0, i.duration > 0 else { return .skip("動画の情報を読めませんでした") }
        if i.isHDR { return .skip("HDR の動画は、色が変わるので、そのまま送ります") }
        if i.audioIsAAC == false { return .skip("音声の形式が AAC ではないので、そのまま送ります") }

        let fps = max(1, i.fps)
        let bpp = i.isHEVC ? bppHEVC : bppAVC
        // 目標は、画質の目安・元の 85%・送れる大きさ のうち、いちばん小さいもの
        let budget = (Double(maxOut) - i.audioBytes) * 8 / i.duration
        let target = max(minBitrate, min(i.width * i.height * fps * bpp, i.srcVideoBitrate * 0.85, budget))
        if target > i.srcVideoBitrate * 0.8, i.fileSize <= Double(maxOut) { return .skip("すでに十分軽い動画です") }
        return .compress(hevc: i.isHEVC, bitrate: Int(target))
    }

    /// 作り直した結果を、使うか。元の 85% 未満に軽くなったときだけ使う（そうでなければ、元のまま送る）
    static func worthUsing(outputSize: Int, inputSize: Int) -> Bool {
        inputSize > 0 && outputSize > 0 && Double(outputSize) < Double(inputSize) * 0.85
    }

    /// 送るときの名前（作り直したものは mp4 になる）
    static func outputName(_ name: String) -> String {
        let base = (name as NSString).deletingPathExtension
        return (base.isEmpty ? "動画" : base) + ".mp4"
    }
}
