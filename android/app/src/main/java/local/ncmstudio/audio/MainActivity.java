package local.ncmstudio.audio;

import android.app.Activity;
import android.Manifest;
import android.content.ClipData;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.UriPermission;
import android.content.pm.PackageManager;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.os.Build;
import android.provider.DocumentsContract;
import android.provider.OpenableColumns;
import android.util.Log;
import android.view.DragAndDropPermissions;
import android.view.DragEvent;
import android.webkit.JavascriptInterface;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import java.io.ByteArrayInputStream;
import java.io.EOFException;
import java.io.IOException;
import java.io.InputStream;
import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.UUID;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import org.json.JSONException;
import org.json.JSONArray;
import org.json.JSONObject;

public final class MainActivity extends Activity {
    private static final String HOST = "appassets.androidplatform.net";
    private static final String URL = "https://" + HOST + "/index.html";
    private static final int PICK_FILE = 1;
    private static final int PICK_FOLDER = 2;
    private static final int PICK_CACHE = 3;
    private static final int READ_CACHE = 4;
    private static final String CACHE_STARTUP_HANDLED = "cacheStartupHandled";
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private final ExecutorService cacheWorker = Executors.newSingleThreadExecutor();
    private WebView page;
    private AndroidConverter encoder;
    private SharedPreferences preferences;
    private SharedPreferences cachePreferences;
    private volatile int cacheScan;
    private List<CacheLibrary.Entry> cacheEntries = Collections.emptyList();
    private volatile Selection selected;
    private volatile boolean validatingSelection;
    private int selectionRequest;
    private volatile Job current;
    private volatile Uri resultUri;
    private DragAndDropPermissions dropPermission;
    private boolean pageReady;
    private boolean cacheStartupHandled;
    private Uri pendingSharedFile;

    @Override public void onCreate(Bundle saved) {
        super.onCreate(saved);
        cacheStartupHandled = saved != null && saved.getBoolean(CACHE_STARTUP_HANDLED);
        preferences = getSharedPreferences("output", MODE_PRIVATE);
        cachePreferences = getSharedPreferences("cache-source", MODE_PRIVATE);
        encoder = new AndroidConverter(getContentResolver(), getCacheDir());
        page = new WebView(this);
        page.setBackgroundColor(0xfff8faff);
        page.getSettings().setJavaScriptEnabled(true);
        page.getSettings().setAllowFileAccess(false);
        page.getSettings().setAllowContentAccess(false);
        page.getSettings().setJavaScriptCanOpenWindowsAutomatically(false);
        page.addJavascriptInterface(new Bridge(), "AudioConverterAndroid");
        page.setWebViewClient(new LocalPage());
        page.setOnDragListener((view, event) -> handleDrag(event));
        setContentView(page);
        acceptShared(getIntent());
        page.loadUrl(URL);
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        state.putBoolean(CACHE_STARTUP_HANDLED, cacheStartupHandled);
    }

    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        setIntent(intent);
        acceptShared(intent);
    }

    private void acceptShared(Intent intent) {
        if (Intent.ACTION_SEND.equals(intent.getAction())) {
            Uri uri = intent.getParcelableExtra(Intent.EXTRA_STREAM);
            if (uri != null) {
                if (pageReady) chooseUri(uri, null);
                else pendingSharedFile = uri;
            }
        }
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        Uri uri = result == RESULT_OK && data != null ? data.getData() : null;
        if (request == PICK_FILE && result == RESULT_OK && data != null) {
            List<Uri> picked = clipUris(data.getClipData());
            if (picked.isEmpty() && uri != null) picked.add(uri);
            chooseUris(picked, null);
        } else if (request == PICK_CACHE && uri != null) {
            try {
                getContentResolver().takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION);
                String previous = cachePreferences.getString("uri", "");
                cachePreferences.edit().putString("uri", uri.toString()).apply();
                // Do not release a grant that the existing output folder may also use.
                if (!previous.isEmpty() && !previous.equals(uri.toString())
                        && !previous.equals(preferences.getString("uri", ""))) {
                    try { getContentResolver().releasePersistableUriPermission(Uri.parse(previous), Intent.FLAG_GRANT_READ_URI_PERMISSION); }
                    catch (SecurityException ignored) { }
                }
                refreshCache();
            } catch (RuntimeException error) {
                notifyPage("onAndroidAudioCache", json("phase", "message", "text", "无法读取所选目录，请重新选择。"));
            }
        } else if (request == PICK_FOLDER) {
            if (uri == null) {
                notifyPage("onAndroidAudioFolder", json("directory", JSONObject.NULL));
                return;
            }
            int flags = Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_GRANT_WRITE_URI_PERMISSION;
            try {
                getContentResolver().takePersistableUriPermission(uri, data.getFlags() & flags);
                Uri document = DocumentsContract.buildDocumentUriUsingTree(uri, DocumentsContract.getTreeDocumentId(uri));
                String name = AndroidConverter.displayName(getContentResolver(), document, "所选文件夹");
                preferences.edit().putString("uri", uri.toString()).putString("directory", name).apply();
                notifyPage("onAndroidAudioFolder", json("directory", name));
            } catch (RuntimeException error) {
                notifyPage("onAndroidAudioFolder", json("error", "无法访问所选目录，请重新选择。"));
            }
        }
    }

    @Override public void onRequestPermissionsResult(int request, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(request, permissions, results);
        if (request == READ_CACHE) refreshCache();
    }

    private Uri grantedCacheTree() {
        String stored = cachePreferences.getString("uri", "");
        if (stored.isEmpty()) return null;
        Uri tree = Uri.parse(stored);
        for (UriPermission grant : getContentResolver().getPersistedUriPermissions()) {
            if (grant.isReadPermission() && tree.equals(grant.getUri())) return tree;
        }
        cachePreferences.edit().remove("uri").apply();
        return null;
    }

    private void showCachePicker(boolean initial) {
        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE).addFlags(
                Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION);
        if (initial) {
            intent.putExtra(DocumentsContract.EXTRA_INITIAL_URI, DocumentsContract.buildDocumentUri(
                    "com.android.externalstorage.documents", "primary:Music"));
        }
        try { startActivityForResult(intent, PICK_CACHE); }
        catch (RuntimeException error) {
            notifyPage("onAndroidAudioCache", json("phase", "message", "text", "系统文件夹选择器无法打开。"));
        }
    }

    private boolean needsLegacyCachePermission() {
        return Build.VERSION.SDK_INT == 29 && checkSelfPermission(Manifest.permission.READ_EXTERNAL_STORAGE)
                != PackageManager.PERMISSION_GRANTED;
    }

    private void startCache() {
        boolean first = !cacheStartupHandled;
        cacheStartupHandled = true;
        Uri tree = grantedCacheTree();
        refreshCache(tree);
        if (!first || tree != null || Intent.ACTION_SEND.equals(getIntent().getAction())) return;
        if (needsLegacyCachePermission()) {
            requestPermissions(new String[] {Manifest.permission.READ_EXTERNAL_STORAGE}, READ_CACHE);
        } else if (Build.VERSION.SDK_INT >= 30) {
            showCachePicker(true);
        }
    }

    private void refreshCache() {
        refreshCache(grantedCacheTree());
    }

    private void refreshCache(Uri tree) {
        int scan = ++cacheScan;
        cacheEntries = Collections.emptyList();
        notifyPage("onAndroidAudioCache", json("phase", "start"));
        cacheWorker.execute(() -> scanCache(scan, tree));
    }

    private void scanCache(int scan, Uri tree) {
        try {
            CacheLibrary contents = CacheLibrary.read(this, tree, () -> cacheScan != scan);
            List<CacheLibrary.Entry> entries = contents.entries;
            if (cacheScan != scan) return;
            runOnUiThread(() -> {
                if (cacheScan != scan) return;
                cacheEntries = entries;
                notifyPage("onAndroidAudioCache", json("phase", "files", "directory", contents.directory,
                        "count", entries.size(), "privateStorage", Build.VERSION.SDK_INT >= 30));
            });
            JSONArray rows = new JSONArray();
            for (int index = 0; index < entries.size() && cacheScan == scan; index++) {
                CacheLibrary.Entry entry = entries.get(index);
                rows.put(json("id", index, "name", entry.relativeName, "title", AudioFormats.displayTitle(entry.name)));
                if (rows.length() == 64 || index + 1 == entries.size()) {
                    cacheEvent(scan, json("phase", "rows", "entries", rows));
                    rows = new JSONArray();
                }
            }
            JSONArray checks = new JSONArray();
            long updated = android.os.SystemClock.elapsedRealtime();
            for (int index = 0; index < entries.size() && cacheScan == scan; index++) {
                checks.put(entries.get(index).inspect(getContentResolver()));
                if (checks.length() == 64 || index + 1 == entries.size()
                        || android.os.SystemClock.elapsedRealtime() - updated >= 250) {
                    cacheEvent(scan, json("phase", "checks", "first", index + 1 - checks.length(),
                            "checked", index + 1, "entries", checks));
                    checks = new JSONArray();
                    updated = android.os.SystemClock.elapsedRealtime();
                }
            }
        } catch (IOException | RuntimeException error) {
            cacheEvent(scan, json("phase", "message", "text", "无法读取缓存目录，请重新选择。"));
        }
    }

    private void cacheEvent(int scan, JSONObject payload) {
        if (cacheScan != scan) return;
        runOnUiThread(() -> {
            if (cacheScan == scan) notifyPage("onAndroidAudioCache", payload);
        });
    }

    private boolean handleDrag(DragEvent event) {
        switch (event.getAction()) {
            case DragEvent.ACTION_DRAG_STARTED:
                return event.getClipDescription() != null;
            case DragEvent.ACTION_DRAG_ENTERED:
                page.evaluateJavascript("window.onAndroidAudioDrag?.(true)", null);
                return true;
            case DragEvent.ACTION_DRAG_EXITED:
            case DragEvent.ACTION_DRAG_ENDED:
                page.evaluateJavascript("window.onAndroidAudioDrag?.(false)", null);
                return true;
            case DragEvent.ACTION_DROP:
                List<Uri> dropped = clipUris(event.getClipData());
                if (dropped.isEmpty()) return false;
                chooseUris(dropped, requestDragAndDropPermissions(event));
                return true;
            default:
                return true;
        }
    }

    private static List<Uri> clipUris(ClipData clip) {
        List<Uri> files = new ArrayList<>();
        if (clip == null) return files;
        for (int index = 0; index < clip.getItemCount(); index++) {
            Uri uri = clip.getItemAt(index).getUri();
            if (uri != null) files.add(uri);
        }
        return files;
    }

    private void chooseUri(Uri uri, DragAndDropPermissions permission) {
        chooseUris(Collections.singletonList(uri), permission);
    }

    private void chooseUris(List<Uri> uris, DragAndDropPermissions permission) {
        Job old = current;
        if (old != null && old.working()) {
            if (permission != null) permission.release();
            return;
        }
        int request = ++selectionRequest;
        validatingSelection = true;
        worker.execute(() -> {
            List<Source> files = new ArrayList<>();
            String issue = "请选择 .ncm 或 .uc 文件。";
            int skipped = 0;
            for (Uri uri : new LinkedHashSet<>(uris)) {
                try {
                    files.add(readSource(uri));
                } catch (IOException | RuntimeException error) {
                    skipped++;
                    issue = error instanceof IOException ? error.getMessage() : "无法打开选中的文件。";
                }
            }
            String message = issue;
            int invalid = skipped;
            runOnUiThread(() -> {
                if (request != selectionRequest || isDestroyed()) {
                    if (permission != null) permission.release();
                    return;
                }
                validatingSelection = false;
                if (files.isEmpty()) {
                    if (permission != null) permission.release();
                    notifyPage("onAndroidAudioFile", json("error", message));
                } else setSelection(files, invalid, permission);
            });
        });
    }

    private Source readSource(Uri uri) throws IOException {
        if (!"content".equals(uri.getScheme())) throw new IOException("请从系统文件选择器打开音频。");
        try (Cursor row = getContentResolver().query(uri,
                new String[]{OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE}, null, null, null)) {
            if (row == null || !row.moveToFirst() || row.isNull(0)) throw new IOException("无法读取选中的文件。");
            String name = row.getString(0);
            if (!AudioFormats.supported(name)) throw new IOException("请选择扩展名为 .ncm 或 .uc 的文件。");
            long size = row.isNull(1) ? -1 : row.getLong(1);
            if (size == 0 || size > AudioFormats.MAX_BYTES) {
                throw new IOException("文件为空或超过 1 GB，请选择一个有效的音频文件。");
            }
            return new Source(uri, name, size);
        }
    }

    private void setSelection(List<Source> files, int skipped, DragAndDropPermissions permission) {
        if (dropPermission != null) dropPermission.release();
        dropPermission = permission;
        Selection choice = new Selection(files);
        selected = choice;
        Source first = files.get(0);
        notifyPage("onAndroidAudioFile", json("name", first.name, "token", choice.token,
                "count", files.size(), "size", first.size < 0 ? JSONObject.NULL : first.size, "skipped", skipped));
    }

    private void notifyPage(String function, JSONObject payload) {
        page.evaluateJavascript("window." + function + "?.(" + payload + ")", null);
    }

    private void chooseCacheEntries(JSONArray indices) {
        if (current != null && current.working()) return;
        List<Source> files = new ArrayList<>();
        LinkedHashSet<Uri> seen = new LinkedHashSet<>();
        int skipped = 0;
        for (int position = 0; position < indices.length(); position++) {
            int index = indices.optInt(position, -1);
            if (index < 0 || index >= cacheEntries.size()) continue;
            CacheLibrary.Entry entry = cacheEntries.get(index);
            if (!seen.add(entry.uri)) continue;
            if (entry.size == 0 || entry.size > AudioFormats.MAX_BYTES) skipped++;
            else files.add(new Source(entry.uri, entry.name, entry.size));
        }
        if (files.isEmpty()) {
            notifyPage("onAndroidAudioFile", json("error", "没有可用的音频文件，请刷新后重试。"));
            return;
        }
        selectionRequest++;
        validatingSelection = false;
        setSelection(files, skipped, null);
    }

    private String installedVersion() {
        try { return getPackageManager().getPackageInfo(getPackageName(), 0).versionName; }
        catch (PackageManager.NameNotFoundException ignored) { return ""; }
    }

    private final class Bridge {
        @JavascriptInterface public void startCache() {
            runOnUiThread(() -> MainActivity.this.startCache());
        }

        @JavascriptInterface public void browseCache() {
            runOnUiThread(() -> showCachePicker(false));
        }

        @JavascriptInterface public void scanCache(boolean askPermission) {
            runOnUiThread(() -> {
                Uri tree = grantedCacheTree();
                if (askPermission && tree == null && needsLegacyCachePermission()) {
                    requestPermissions(new String[] {Manifest.permission.READ_EXTERNAL_STORAGE}, READ_CACHE);
                } else refreshCache(tree);
            });
        }

        @JavascriptInterface public void chooseCached(int index) {
            runOnUiThread(() -> chooseCacheEntries(new JSONArray().put(index)));
        }

        @JavascriptInterface public void chooseCachedFiles(String indices) {
            try {
                JSONArray entries = new JSONArray(indices);
                runOnUiThread(() -> chooseCacheEntries(entries));
            } catch (JSONException ignored) { }
        }

        @JavascriptInterface public String config() {
            return json("ready", true, "version", installedVersion(), "directory",
                    preferences.getString("directory", AndroidConverter.DEFAULT_DIR)).toString();
        }

        @JavascriptInterface public String resetOutputFolder() {
            if (current != null && current.working()) return json("error", "请等转换完成后再更改目录。").toString();
            preferences.edit().remove("uri").remove("directory").apply();
            return json("directory", AndroidConverter.DEFAULT_DIR).toString();
        }

        @JavascriptInterface public void chooseFile() {
            runOnUiThread(() -> {
                Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                        .setType("*/*").putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true)
                        .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
                try { startActivityForResult(intent, PICK_FILE); }
                catch (RuntimeException error) {
                    notifyPage("onAndroidAudioFile", json("error", "系统文件选择器无法打开。"));
                }
            });
        }

        @JavascriptInterface public void chooseFolder() {
            runOnUiThread(() -> {
                Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE).addFlags(
                        Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_GRANT_WRITE_URI_PERMISSION
                        | Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION);
                try { startActivityForResult(intent, PICK_FOLDER); }
                catch (RuntimeException error) {
                    notifyPage("onAndroidAudioFolder", json("error", "系统文件夹选择器无法打开。"));
                }
            });
        }

        @JavascriptInterface public synchronized String start(String token) {
            if (validatingSelection) return json("error", "正在读取选中的文件，请稍候。").toString();
            Selection source = selected;
            if (source == null || !source.token.equals(token)) {
                return json("error", "请重新选择音频文件。").toString();
            }
            if (current != null && current.working()) {
                return json("error", "正在处理上一份文件，请稍候。").toString();
            }
            String directory = preferences.getString("uri", null);
            Uri target = directory == null ? null : Uri.parse(directory);
            Job job = new Job();
            current = job;
            resultUri = null;
            worker.execute(() -> runJob(job, source, target));
            return json("id", job.id).toString();
        }

        @JavascriptInterface public String job(String id) {
            Job job = current;
            return (job != null && job.id.equals(id)
                    ? job.snapshot() : json("error", "找不到此转换任务。")).toString();
        }

        @JavascriptInterface public String openResult() {
            Uri uri = resultUri;
            if (uri == null) return json("error", "找不到已保存的文件。").toString();
            try {
                Intent intent = new Intent(Intent.ACTION_VIEW).setDataAndType(uri, "audio/mpeg")
                        .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
                startActivity(intent);
                return json("opened", true).toString();
            } catch (RuntimeException error) {
                return json("error", "没有可以打开 MP3 的应用，请从保存目录打开。").toString();
            }
        }
    }

    private void runJob(Job job, Selection source, Uri target) {
        List<String> errors = new ArrayList<>();
        AndroidConverter.Result last = null;
        int total = source.files.size();
        for (int index = 0; index < total; index++) {
            Source file = source.files.get(index);
            int complete = index;
            String position = total == 1 ? "" : (index + 1) + "/" + total + " · ";
            job.progress((int)(complete * 100L / total), position + "正在读取音频文件");
            String error = null;
            try {
                last = encoder.convert(file.uri, file.name, target, (percent, status) ->
                        job.progress((int)((complete * 100L + percent) / total), position + status));
            } catch (AudioFormats.FormatException format) {
                error = format.getMessage();
            } catch (EOFException incomplete) {
                error = "音频文件不完整，请重新获取源文件。";
            } catch (Exception | LinkageError failure) {
                Log.w("AudioConverter", "Conversion failed", failure);
                error = "转换失败，请检查音频和保存目录后重试。";
            }
            if (error != null) errors.add(total == 1 ? error : file.name + " · " + error);
        }
        resultUri = last == null ? null : last.uri;
        job.finish(last, total, errors);
    }

    private final class LocalPage extends WebViewClient {
        @Override public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
            return !local(request.getUrl());
        }

        @Override public WebResourceResponse shouldInterceptRequest(WebView view, WebResourceRequest request) {
            Uri uri = request.getUrl();
            if (!local(uri)) return missing();
            String path = uri.getPath();
            if (path == null || path.contains("..")) return missing();
            if (path.equals("/")) path = "/index.html";
            String type = path.endsWith(".js") ? "text/javascript" : path.endsWith(".css") ? "text/css"
                    : path.endsWith(".svg") ? "image/svg+xml" : path.endsWith(".woff2") ? "font/woff2"
                    : "text/html";
            try {
                InputStream stream = getAssets().open("web" + path);
                return new WebResourceResponse(type, type.startsWith("text/") ? "utf-8" : null,
                        200, "OK", Collections.singletonMap("Content-Security-Policy",
                        "default-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'none'"), stream);
            } catch (IOException missing) {
                return missing();
            }
        }

        @Override public void onPageFinished(WebView view, String url) {
            if (local(Uri.parse(url))) {
                pageReady = true;
                if (pendingSharedFile != null) {
                    chooseUri(pendingSharedFile, null);
                    pendingSharedFile = null;
                }
            }
        }

        private boolean local(Uri uri) {
            return "https".equals(uri.getScheme()) && HOST.equals(uri.getHost()) && uri.getPort() == -1;
        }

        private WebResourceResponse missing() {
            return new WebResourceResponse("text/plain", "utf-8", 404, "Not found",
                    Collections.emptyMap(), new ByteArrayInputStream(new byte[0]));
        }
    }

    private static final class Source {
        final Uri uri;
        final String name;
        final long size;

        Source(Uri uri, String name, long size) { this.uri = uri; this.name = name; this.size = size; }
    }

    private static final class Selection {
        final List<Source> files;
        final String token = UUID.randomUUID().toString();

        Selection(List<Source> files) { this.files = files; }
    }

    private static final class Job {
        final String id = UUID.randomUUID().toString();
        private String state = "working";
        private String message = "正在准备转换";
        private int percent;
        private int count;
        private List<String> errors;
        private AndroidConverter.Result output;

        synchronized boolean working() { return state.equals("working"); }

        synchronized void progress(int percent, String message) {
            if (working() && percent >= this.percent) {
                this.percent = percent;
                this.message = message;
            }
        }

        synchronized void finish(AndroidConverter.Result result, int count, List<String> errors) {
            state = result == null ? "failed" : "done";
            percent = 100;
            message = count == 1 ? (result == null ? errors.get(0) : "转换完成")
                    : "已转换 " + (count - errors.size()) + "/" + count + " 个文件";
            output = result;
            this.count = count;
            this.errors = errors;
        }

        synchronized JSONObject snapshot() {
            JSONObject status = json("state", state, "percent", percent, "message", message,
                    "count", count, "errors", errors == null ? new JSONArray() : new JSONArray(errors));
            if (output != null) {
                try { status.put("filename", output.name).put("size", output.bytes); }
                catch (JSONException error) { throw new IllegalStateException(error); }
            }
            return status;
        }
    }

    private static JSONObject json(Object... entries) {
        JSONObject output = new JSONObject();
        try {
            for (int i = 0; i < entries.length; i += 2) output.put((String) entries[i], entries[i + 1]);
        } catch (JSONException error) {
            throw new IllegalStateException(error);
        }
        return output;
    }

    @Override protected void onDestroy() {
        selectionRequest++;
        worker.shutdown();
        cacheScan++;
        cacheWorker.shutdownNow();
        if (dropPermission != null) dropPermission.release();
        page.destroy();
        super.onDestroy();
    }
}
