package local.ncmstudio.audio;

import android.Manifest;
import android.content.ContentResolver;
import android.content.Context;
import android.content.pm.PackageManager;
import android.database.Cursor;
import android.net.Uri;
import android.os.Build;
import android.os.Environment;
import android.os.storage.StorageManager;
import android.os.storage.StorageVolume;
import android.provider.DocumentsContract;
import android.provider.DocumentsContract.Document;
import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.function.BooleanSupplier;

final class CacheLibrary {
    private static final String[] KNOWN_DIRECTORIES = {
        "netease/cloudmusic/Cache/Music",
        "Android/data/com.netease.cloudmusic/cache",
        "Android/data/com.netease.cloudmusic/files/cache",
        "Android/data/com.netease.cloudmusic/files/netease/cloudmusic/Cache/Music",
        "netease/cloudmusic/Music",
        "Music/NetEase-cache"
    };
    private static final String[] COLUMNS = {Document.COLUMN_DOCUMENT_ID, Document.COLUMN_DISPLAY_NAME,
        Document.COLUMN_MIME_TYPE, Document.COLUMN_SIZE, Document.COLUMN_LAST_MODIFIED};

    static final class Entry {
        final Uri uri;
        final String name;
        final String relativeName;
        final long size;
        final long modified;

        Entry(Uri uri, String name, String relativeName, long size, long modified) {
            this.uri = uri;
            this.name = name;
            this.relativeName = relativeName;
            this.size = size;
            this.modified = modified;
        }

        String inspect(ContentResolver resolver) {
            File file = "file".equals(uri.getScheme()) ? new File(uri.getPath()) : null;
            try (InputStream stream = resolver.openInputStream(uri)) {
                String state = AudioFormats.inspect(stream, size, name);
                if (file != null && (file.length() != size || file.lastModified() != modified)) {
                    return "文件已变化 · 请刷新";
                }
                if (file == null && modified != 0) {
                    try (Cursor row = resolver.query(uri, new String[] {Document.COLUMN_SIZE,
                            Document.COLUMN_LAST_MODIFIED}, null, null, null)) {
                        if (row != null && row.moveToFirst() && (row.getLong(1) != modified
                                || size >= 0 && row.getLong(0) != size)) return "文件已变化 · 请刷新";
                    }
                }
                return state;
            } catch (IOException | RuntimeException inaccessible) {
                return "无法读取";
            }
        }
    }

    final List<Entry> entries = new ArrayList<>();
    String directory;

    static CacheLibrary read(Context context, Uri tree, BooleanSupplier cancelled) throws IOException {
        CacheLibrary result = new CacheLibrary();
        if (tree != null) {
            result.readTree(context.getContentResolver(), tree, cancelled);
        } else {
            ArrayList<String> locations = new ArrayList<>();
            for (Map.Entry<File, String> volume : sharedVolumes(context).entrySet()) {
                if (cancelled.getAsBoolean()) break;
                for (String path : KNOWN_DIRECTORIES) {
                    if (cancelled.getAsBoolean()) break;
                    if (result.readFiles(new File(volume.getKey(), path), cancelled)) {
                        locations.add(volume.getValue() + "/" + path);
                    }
                }
            }
            if (locations.isEmpty() && Build.VERSION.SDK_INT == 29
                    && context.checkSelfPermission(Manifest.permission.READ_EXTERNAL_STORAGE) == PackageManager.PERMISSION_GRANTED) {
                for (Map.Entry<File, String> volume : sharedVolumes(context).entrySet()) {
                    for (String path : new String[] {"Music", "Download", "Documents"}) {
                        if (cancelled.getAsBoolean()) break;
                        if (result.readFiles(new File(volume.getKey(), path), cancelled)) {
                            locations.add(volume.getValue() + "/" + path);
                        }
                    }
                }
            }
            result.directory = String.join("\n", locations);
        }
        result.entries.sort(Comparator.comparingLong((Entry entry) -> entry.modified).reversed()
                .thenComparing(entry -> entry.name));
        return result;
    }

    private static Map<File, String> sharedVolumes(Context context) {
        Map<File, String> roots = new LinkedHashMap<>();
        roots.put(Environment.getExternalStorageDirectory(), "内部存储");
        StorageManager manager = context.getSystemService(StorageManager.class);
        if (manager == null) return roots;
        for (File appFiles : context.getExternalFilesDirs(null)) {
            if (appFiles == null) continue;
            StorageVolume volume = manager.getStorageVolume(appFiles);
            if (volume == null || volume.isPrimary()) continue;
            File root = Build.VERSION.SDK_INT >= 30 ? volume.getDirectory() : appFiles;
            if (Build.VERSION.SDK_INT < 30) {
                // The app directory is Android/data/<package>/files relative to the volume root.
                for (int level = 0; root != null && level < 4; level++) root = root.getParentFile();
            }
            if (root != null && root.isDirectory()) roots.put(root, volume.getDescription(context));
        }
        return roots;
    }

    private boolean readFiles(File folder, BooleanSupplier cancelled) throws IOException {
        if (!folder.isDirectory() || !folder.canRead()) return false;
        int before = entries.size();
        String prefix = folder.getCanonicalPath() + "/";
        ArrayDeque<File> pending = new ArrayDeque<>();
        Set<String> seen = new HashSet<>();
        pending.push(folder);
        while (!pending.isEmpty() && !cancelled.getAsBoolean()) {
            File current = pending.pop();
            if (!seen.add(current.getCanonicalPath())) continue;
            File[] children = current.listFiles();
            if (children == null) continue;
            for (File child : children) {
                String path = child.getCanonicalPath();
                if (!path.startsWith(prefix)) continue;
                if (child.isDirectory()) pending.push(child);
                else if (AudioFormats.supported(child.getName()) && child.isFile()) {
                    entries.add(new Entry(Uri.fromFile(child), child.getName(), path.substring(prefix.length()),
                            child.length(), child.lastModified()));
                }
            }
        }
        return entries.size() > before;
    }

    private void readTree(ContentResolver resolver, Uri tree, BooleanSupplier cancelled) throws IOException {
        String root = DocumentsContract.getTreeDocumentId(tree);
        Uri document = DocumentsContract.buildDocumentUriUsingTree(tree, root);
        String name = AndroidConverter.displayName(resolver, document, "所选缓存目录");
        directory = "com.android.externalstorage.documents".equals(tree.getAuthority()) && root.startsWith("primary:")
                ? "内部存储/" + root.substring("primary:".length()) : name;
        ArrayDeque<String> pending = new ArrayDeque<>();
        Set<String> seen = new HashSet<>();
        pending.push(root);
        while (!pending.isEmpty() && !cancelled.getAsBoolean()) {
            String id = pending.pop();
            if (!seen.add(id)) continue;
            Uri children = DocumentsContract.buildChildDocumentsUriUsingTree(tree, id);
            try (Cursor rows = resolver.query(children, COLUMNS, null, null, null)) {
                if (rows == null && id.equals(root)) throw new IOException("无法打开缓存目录");
                while (rows != null && rows.moveToNext() && !cancelled.getAsBoolean()) {
                    String child = rows.getString(0);
                    if (child == null) continue;
                    if (Document.MIME_TYPE_DIR.equals(rows.getString(2))) {
                        pending.push(child);
                    } else {
                        String filename = rows.getString(1);
                        if (filename != null && AudioFormats.supported(filename)) {
                            Uri uri = DocumentsContract.buildDocumentUriUsingTree(tree, child);
                            String relative = "com.android.externalstorage.documents".equals(tree.getAuthority())
                                    && child.startsWith(root + "/") ? child.substring(root.length() + 1) : filename;
                            entries.add(new Entry(uri, filename, relative, rows.isNull(3) ? -1 : rows.getLong(3), rows.getLong(4)));
                        }
                    }
                }
            } catch (RuntimeException inaccessible) {
                if (id.equals(root)) throw inaccessible;
            }
        }
    }
}
