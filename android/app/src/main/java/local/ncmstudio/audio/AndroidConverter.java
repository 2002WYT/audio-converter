package local.ncmstudio.audio;

import android.content.ContentResolver;
import android.content.ContentValues;
import android.database.Cursor;
import android.net.Uri;
import android.provider.DocumentsContract;
import android.provider.MediaStore;
import android.provider.OpenableColumns;
import java.io.BufferedOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.nio.file.Files;

final class AndroidConverter {
    static final String DEFAULT_DIR = "Music/MP3-320kbps";

    interface Progress { void update(int percent, String message); }

    static final class Result {
        final Uri uri;
        final String name;
        final long bytes;

        Result(Uri uri, String name, long bytes) {
            this.uri = uri;
            this.name = name;
            this.bytes = bytes;
        }
    }

    private final ContentResolver resolver;
    private final File cache;

    AndroidConverter(ContentResolver resolver, File cache) {
        this.resolver = resolver;
        this.cache = cache;
    }

    Result convert(Uri source, String name, Uri target, Progress progress) throws Exception {
        File audio = File.createTempFile("unpacked-", ".audio", cache);
        try {
            progress.update(13, "正在读取音频文件");
            try (InputStream input = resolver.openInputStream(source);
                 OutputStream output = new BufferedOutputStream(new FileOutputStream(audio))) {
                if (input == null) throw new IOException("无法打开源文件");
                AudioFormats.unpack(input, output, name);
            }
            File mp3 = File.createTempFile("converted-", ".mp3", cache);
            try {
                PlatformAudio.encode(audio, mp3, progress);
                return save(mp3, AudioFormats.outputName(name), target);
            } finally {
                Files.deleteIfExists(mp3.toPath());
            }
        } finally {
            Files.deleteIfExists(audio.toPath());
        }
    }

    private Result save(File mp3, String name, Uri tree) throws IOException {
        Uri output;
        if (tree == null) {
            ContentValues properties = new ContentValues();
            properties.put(MediaStore.Audio.Media.DISPLAY_NAME, name);
            properties.put(MediaStore.Audio.Media.MIME_TYPE, "audio/mpeg");
            properties.put(MediaStore.Audio.Media.RELATIVE_PATH, DEFAULT_DIR + "/");
            properties.put(MediaStore.Audio.Media.IS_PENDING, 1);
            output = resolver.insert(MediaStore.Audio.Media.EXTERNAL_CONTENT_URI, properties);
        } else {
            Uri document = DocumentsContract.buildDocumentUriUsingTree(tree, DocumentsContract.getTreeDocumentId(tree));
            output = DocumentsContract.createDocument(resolver, document, "audio/mpeg", name);
        }
        if (output == null) throw new IOException("无法在保存目录创建文件");
        try {
            try (OutputStream file = resolver.openOutputStream(output, "w")) {
                if (file == null) throw new IOException("无法写入输出文件");
                Files.copy(mp3.toPath(), file);
            }
            if (tree == null) {
                ContentValues published = new ContentValues();
                published.put(MediaStore.Audio.Media.IS_PENDING, 0);
                if (resolver.update(output, published, null, null) == 0) throw new IOException("发布输出失败");
            }
        } catch (IOException | RuntimeException failure) {
            try {
                if (tree == null) resolver.delete(output, null, null);
                else DocumentsContract.deleteDocument(resolver, output);
            } catch (Exception ignored) {
                failure.addSuppressed(ignored);
            }
            throw failure;
        }
        return new Result(output, displayName(resolver, output, name), mp3.length());
    }

    static String displayName(ContentResolver resolver, Uri uri, String fallback) {
        try (Cursor row = resolver.query(uri, new String[]{OpenableColumns.DISPLAY_NAME}, null, null, null)) {
            if (row != null && row.moveToFirst() && !row.isNull(0)) return row.getString(0);
        } catch (RuntimeException ignored) {
            // Some document providers give write permission without exposing metadata.
        }
        return fallback;
    }
}
