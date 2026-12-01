import AVFoundation
import CoreMedia
import Foundation

/// 動画を、画質を保ったまま軽くする（Mac の中だけで変換。外部には送らない）。
/// 映像だけを、解像度・コマ数・向き・色の情報はそのままに、VideoPlan が決めたビットレートで作り直す。音声は作り直さずにコピーする。
/// 軽くしないほうがよい（HDR・すでに軽い・変換に失敗など）ときは nil を返す（呼び出し側が、元のまま送る）。
enum VideoCompressor {
    /// - Parameters:
    ///   - onProgress: 0〜1（別のスレッドから呼ばれる）
    ///   - onSkip: 軽くしなかった理由（別のスレッドから呼ばれる）
    /// - Returns: 軽くした動画（一時フォルダの mp4）。使い終わったら、呼び出し側が消す
    static func compress(_ input: URL, onProgress: @escaping (Double) -> Void, onSkip: @escaping (String) -> Void) async -> URL? {
        let asset = AVURLAsset(url: input)
        let fileSize = Double((try? FileManager.default.attributesOfItem(atPath: input.path)[.size] as? NSNumber)?.intValue ?? 0)
        do {
            guard let vTrack = try await asset.loadTracks(withMediaType: .video).first else {
                onSkip("映像を読めませんでした")
                return nil
            }
            let aTrack = try await asset.loadTracks(withMediaType: .audio).first
            let duration = try await asset.load(.duration).seconds
            let (size, transform, fps, rate) = try await vTrack.load(.naturalSize, .preferredTransform, .nominalFrameRate, .estimatedDataRate)
            let vFormats = try await vTrack.load(.formatDescriptions)
            guard let vFormat = vFormats.first else { onSkip("映像の形式を読めませんでした"); return nil }

            // 音声: AAC なら、そのままコピーする
            var aFormat: CMFormatDescription?
            var audioBytes = 0.0
            if let aTrack {
                aFormat = try await aTrack.load(.formatDescriptions).first
                let audioRate = try await aTrack.load(.estimatedDataRate)
                audioBytes = Double(audioRate) / 8 * duration
            }
            let audioIsAAC: Bool? = aTrack == nil ? nil : (aFormat.map { CMFormatDescriptionGetMediaSubType($0) == kAudioFormatMPEG4AAC } ?? false)

            // HDR（HLG・PQ）かどうか
            let transfer = CMFormatDescriptionGetExtension(vFormat, extensionKey: kCMFormatDescriptionExtension_TransferFunction) as? String
            let characteristics = try await vTrack.load(.mediaCharacteristics)
            let hdr = transfer == (kCMFormatDescriptionTransferFunction_ITU_R_2100_HLG as String)
                || transfer == (kCMFormatDescriptionTransferFunction_SMPTE_ST_2084_PQ as String)
                || characteristics.contains(.containsHDRVideo)

            let srcRate = rate > 0 ? Double(rate) : fileSize * 8 / max(duration, 0.001)
            let decision = VideoPlan.decide(VideoPlan.Input(
                width: Double(size.width), height: Double(size.height), fps: Double(fps), duration: duration,
                srcVideoBitrate: max(0, srcRate - audioBytes * 8 / max(duration, 0.001)), audioBytes: audioBytes, fileSize: fileSize,
                isHEVC: CMFormatDescriptionGetMediaSubType(vFormat) == kCMVideoCodecType_HEVC, isHDR: hdr, audioIsAAC: audioIsAAC))
            guard case .compress(let hevc, let bitrate) = decision else {
                if case .skip(let why) = decision { onSkip(why) }
                return nil
            }

            // ---- 作り直す ----
            let folder = FileManager.default.temporaryDirectory.appendingPathComponent("ClipShelf-" + UUID().uuidString, isDirectory: true)
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            let output = folder.appendingPathComponent(VideoPlan.outputName(input.lastPathComponent))
            func discard() { try? FileManager.default.removeItem(at: folder) }

            let reader = try AVAssetReader(asset: asset)
            let vOut = AVAssetReaderTrackOutput(track: vTrack, outputSettings: [
                kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange,
            ])
            vOut.alwaysCopiesSampleData = false
            guard reader.canAdd(vOut) else { discard(); onSkip("映像を読めませんでした"); return nil }
            reader.add(vOut)
            var aOut: AVAssetReaderTrackOutput?
            if let aTrack {
                let out = AVAssetReaderTrackOutput(track: aTrack, outputSettings: nil)   // 作り直さずに、そのまま取り出す
                out.alwaysCopiesSampleData = false
                if reader.canAdd(out) { reader.add(out); aOut = out }
            }

            let writer = try AVAssetWriter(outputURL: output, fileType: .mp4)
            var props: [String: Any] = [
                AVVideoAverageBitRateKey: bitrate,
                AVVideoExpectedSourceFrameRateKey: Int(fps.rounded()),
                AVVideoMaxKeyFrameIntervalKey: max(1, Int((fps * 2).rounded())),
            ]
            if !hevc { props[AVVideoProfileLevelKey] = AVVideoProfileLevelH264HighAutoLevel }
            var settings: [String: Any] = [
                AVVideoCodecKey: hevc ? AVVideoCodecType.hevc : AVVideoCodecType.h264,
                AVVideoWidthKey: Int(size.width),
                AVVideoHeightKey: Int(size.height),
                AVVideoCompressionPropertiesKey: props,
            ]
            // 色の情報（原色・伝達関数・行列）を、元のものに合わせる
            if let p = CMFormatDescriptionGetExtension(vFormat, extensionKey: kCMFormatDescriptionExtension_ColorPrimaries) as? String,
               let t = transfer,
               let m = CMFormatDescriptionGetExtension(vFormat, extensionKey: kCMFormatDescriptionExtension_YCbCrMatrix) as? String {
                settings[AVVideoColorPropertiesKey] = [
                    AVVideoColorPrimariesKey: p, AVVideoTransferFunctionKey: t, AVVideoYCbCrMatrixKey: m,
                ]
            }
            let vIn = AVAssetWriterInput(mediaType: .video, outputSettings: settings)
            vIn.expectsMediaDataInRealTime = false
            vIn.transform = transform   // 縦向きなどの向きを引き継ぐ
            guard writer.canAdd(vIn) else { discard(); onSkip("この Mac では、動画を作り直せません"); return nil }
            writer.add(vIn)
            var aIn: AVAssetWriterInput?
            if aOut != nil, let aFormat {
                let input = AVAssetWriterInput(mediaType: .audio, outputSettings: nil, sourceFormatHint: aFormat)
                input.expectsMediaDataInRealTime = false
                if writer.canAdd(input) { writer.add(input); aIn = input }
            }

            guard reader.startReading(), writer.startWriting() else {
                discard()
                onSkip("動画の変換を始められませんでした")
                return nil
            }
            writer.startSession(atSourceTime: .zero)

            let group = DispatchGroup()
            func pump(_ input: AVAssetWriterInput, _ source: AVAssetReaderTrackOutput, _ label: String, progress: Bool) {
                group.enter()
                let queue = DispatchQueue(label: "clipshelf.video." + label)
                input.requestMediaDataWhenReady(on: queue) {
                    while input.isReadyForMoreMediaData {
                        guard let sample = source.copyNextSampleBuffer() else {
                            input.markAsFinished()
                            group.leave()
                            return
                        }
                        if progress, duration > 0 {
                            onProgress(min(0.99, CMSampleBufferGetPresentationTimeStamp(sample).seconds / duration))
                        }
                        if !input.append(sample) {
                            input.markAsFinished()
                            group.leave()
                            return
                        }
                    }
                }
            }
            pump(vIn, vOut, "video", progress: true)
            if let aIn, let aOut { pump(aIn, aOut, "audio", progress: false) }
            await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
                group.notify(queue: .global()) { continuation.resume() }
            }

            guard reader.status != .failed, writer.status != .failed else {
                reader.cancelReading()
                writer.cancelWriting()
                discard()
                onSkip("動画の変換に失敗しました")
                return nil
            }
            await writer.finishWriting()
            guard writer.status == .completed else {
                discard()
                onSkip("動画の変換に失敗しました")
                return nil
            }
            let outSize = (try? FileManager.default.attributesOfItem(atPath: output.path)[.size] as? NSNumber)?.intValue ?? 0
            guard VideoPlan.worthUsing(outputSize: outSize, inputSize: Int(fileSize)) else {
                discard()
                onSkip("軽くなる量が小さいので、そのまま送ります")
                return nil
            }
            onProgress(1)
            return output
        } catch {
            onSkip("動画を読めませんでした")
            return nil
        }
    }
}
