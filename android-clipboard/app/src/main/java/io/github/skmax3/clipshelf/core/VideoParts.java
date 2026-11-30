package io.github.skmax3.clipshelf.core;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.Locale;

/**
 * 動画の小分け送受信（中継サーバーは 1 件 8MB までなので、動画は約 6MB ずつに分けて、1 つずつ暗号化して送る）。
 * 受け取った側は、届いた分をファイルに置いていき、全部そろったら 1 つにつなぐ（途中でアプリが止まっても続きから）。
 * Android に依存しない Java で書いてあり、tests/CoreTest.java で試す。
 */
public final class VideoParts {
    /** 1 つ分の大きさ（中継サーバーの上限 8MB に、暗号化の分の余裕を持たせる） */
    public static final int PART_SIZE = 6 * 1024 * 1024;
    /** 送れる動画の大きさ（これを超える動画は送らない） */
    public static final long MAX_BYTES = 64L * 1024 * 1024;
    /** 何個までに分けた動画を受け取るか（64MB ÷ 6MB で 11 個。余裕を見て） */
    public static final int MAX_PARTS = 16;

    private VideoParts() {}

    /** 全部で何個に分けるか（空は 1 個） */
    public static int partCount(long size) {
        return (int) Math.max(1, (size + PART_SIZE - 1) / PART_SIZE);
    }

    /** 動画の ID は 16 桁の 16 進数（フォルダ名に使うので、これ以外は受け取らない） */
    public static boolean isValidId(String id) {
        if (id == null || id.length() != 16) return false;
        for (int i = 0; i < id.length(); i++) {
            if ("0123456789abcdef".indexOf(id.charAt(i)) < 0) return false;
        }
        return true;
    }

    /** 動画の ID を作る（16 桁の 16 進数） */
    public static String newId() {
        byte[] b = new byte[8];
        new java.security.SecureRandom().nextBytes(b);
        StringBuilder s = new StringBuilder();
        for (byte x : b) s.append(String.format(Locale.ROOT, "%02x", x & 0xff));
        return s.toString();
    }

    /** 届いた名前を、保存してよいファイル名にする（フォルダの区切りなどを除く。空なら「動画.mp4」） */
    public static String safeName(String name) {
        String s = name == null ? "" : name.replaceAll("[/\\\\:*?\"<>|\\u0000]", "_").trim();
        while (s.startsWith(".")) s = s.substring(1);
        if (s.isEmpty()) s = "動画.mp4";
        if (s.length() > 120) {
            int dot = s.lastIndexOf('.');
            String ext = dot > 0 && s.length() - dot <= 9 ? s.substring(dot) : "";
            s = s.substring(0, 100) + ext;
        }
        return s;
    }

    /** 名前に動画の拡張子がなければ、形式から付ける */
    public static String withExtension(String name, String mime) {
        String lower = name.toLowerCase(Locale.ROOT);
        for (String e : new String[] {".mp4", ".mov", ".m4v", ".webm", ".3gp", ".mkv"}) {
            if (lower.endsWith(e)) return name;
        }
        return name + ("video/quicktime".equals(mime) ? ".mov" : ".mp4");
    }

    /**
     * 届いた 1 つ分を、root/&lt;id&gt;/&lt;番号&gt;.part に置く。全部そろったら true。
     * 番号・個数・ID が正しくないもの、個数が食い違うもの、すでにある番号は無視する（false）
     */
    public static boolean store(File root, String id, int index, int count, byte[] data) {
        if (!isValidId(id) || count < 1 || count > MAX_PARTS || index < 0 || index >= count) return false;
        File dir = new File(root, id);
        //noinspection ResultOfMethodCallIgnored
        dir.mkdirs();
        File countFile = new File(dir, "count");
        try {
            if (countFile.isFile()) {
                String saved = new String(Files.readAllBytes(countFile.toPath()), StandardCharsets.UTF_8).trim();
                if (!saved.equals(String.valueOf(count))) return false;
            } else {
                Files.write(countFile.toPath(), String.valueOf(count).getBytes(StandardCharsets.UTF_8));
            }
            File part = new File(dir, index + ".part");
            if (!part.isFile()) {
                File tmp = new File(dir, index + ".tmp");
                try (FileOutputStream out = new FileOutputStream(tmp)) {
                    out.write(data);
                }
                if (!tmp.renameTo(part)) return false;
            }
        } catch (IOException e) {
            return false;
        }
        for (int i = 0; i < count; i++) {
            if (!new File(dir, i + ".part").isFile()) return false;
        }
        return true;
    }

    /** そろった分を番号順につないで dest に書き、置いてあった分を消す。成功したら true */
    public static boolean assemble(File root, String id, int count, File dest) {
        File dir = new File(root, id);
        File parent = dest.getParentFile();
        if (parent != null) //noinspection ResultOfMethodCallIgnored
            parent.mkdirs();
        try (FileOutputStream out = new FileOutputStream(dest)) {
            for (int i = 0; i < count; i++) {
                File part = new File(dir, i + ".part");
                if (!part.isFile()) {
                    out.close();
                    //noinspection ResultOfMethodCallIgnored
                    dest.delete();
                    return false;
                }
                out.write(Files.readAllBytes(part.toPath()));
            }
        } catch (IOException e) {
            //noinspection ResultOfMethodCallIgnored
            dest.delete();
            return false;
        }
        deleteRecursively(dir);
        return true;
    }

    /** 途中のまま olderThanMillis 以上たったもの（相手が送るのをやめたなど）を消す（普通は 24 時間） */
    public static void removeStale(File root, long olderThanMillis) {
        File[] dirs = root.listFiles();
        if (dirs == null) return;
        long now = System.currentTimeMillis();
        for (File d : dirs) {
            if (now - d.lastModified() > olderThanMillis) deleteRecursively(d);
        }
    }

    public static void deleteRecursively(File f) {
        File[] children = f.listFiles();
        if (children != null) for (File c : children) deleteRecursively(c);
        //noinspection ResultOfMethodCallIgnored
        f.delete();
    }
}
