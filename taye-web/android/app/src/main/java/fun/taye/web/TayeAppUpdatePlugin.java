package fun.taye.web;

import android.content.ClipData;
import android.content.Intent;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.content.pm.Signature;
import android.net.Uri;
import android.os.Build;
import android.provider.Settings;
import android.util.JsonReader;
import android.util.JsonToken;
import androidx.core.content.FileProvider;
import androidx.lifecycle.Lifecycle;
import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.StringReader;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.StandardCopyOption;
import java.security.DigestOutputStream;
import java.security.MessageDigest;
import java.util.HashSet;
import java.util.Arrays;
import java.util.Set;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import javax.net.ssl.HttpsURLConnection;

@CapacitorPlugin(name = "TayeAppUpdate")
public final class TayeAppUpdatePlugin extends Plugin {
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private Release offered;
    private Release downloaded;

    private record Release(int code, String name, String notes, String url, String sha256, Long size) {}

    @PluginMethod
    public void check(PluginCall call) {
        worker.execute(() -> {
            try {
                offered = null;
                PackageInfo current = currentPackage();
                JSObject response = new JSObject();
                response.put("currentVersionCode", version(current));
                response.put("currentVersionName", current.versionName);
                HttpsURLConnection connection = request(TayeUpdatePolicy.ROOT + "latest.json");
                try (ByteArrayOutputStream output = new ByteArrayOutputStream()) {
                    requireSizeAndStatus(connection, TayeUpdatePolicy.MAX_MANIFEST);
                    try (InputStream input = connection.getInputStream()) {
                        TayeUpdatePolicy.copyBounded(input, output, TayeUpdatePolicy.MAX_MANIFEST, deadline(20));
                    }
                    Release latest = parse(new String(output.toByteArray(), StandardCharsets.UTF_8));
                    if (latest.code > version(current)) {
                        offered = latest;
                        JSObject update = new JSObject();
                        update.put("versionCode", latest.code);
                        update.put("versionName", latest.name);
                        update.put("notes", latest.notes);
                        response.put("update", update);
                    }
                } finally {
                    connection.disconnect();
                }
                call.resolve(response);
            } catch (Exception ignored) {
                call.reject("无法检查更新，请稍后重试。");
            }
        });
    }

    @PluginMethod
    public void install(PluginCall call) {
        worker.execute(() -> {
            Release target = offered;
            try {
                if (target == null || target.code <= version(currentPackage())) {
                    call.reject("没有可安装的新版本，请重新检查。");
                    return;
                }
                if (!getContext().getPackageManager().canRequestPackageInstalls()) {
                    launch(call, new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                        Uri.parse("package:" + getContext().getPackageName())), "permission");
                    return;
                }
                File apk = verifiedFile(target);
                Uri uri = FileProvider.getUriForFile(getContext(), getContext().getPackageName() + ".updates", apk);
                Intent intent = new Intent(Intent.ACTION_INSTALL_PACKAGE);
                intent.setDataAndType(uri, "application/vnd.android.package-archive");
                intent.setClipData(ClipData.newRawUri("Taye update", uri));
                intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
                PackageManager manager = getContext().getPackageManager();
                ResolveInfo installer = manager.resolveActivity(intent, PackageManager.MATCH_DEFAULT_ONLY | PackageManager.MATCH_SYSTEM_ONLY);
                if (installer == null || installer.activityInfo == null) {
                    call.reject("系统安装器不可用。");
                    return;
                }
                intent.setClassName(installer.activityInfo.packageName, installer.activityInfo.name);
                launch(call, intent, "installer");
            } catch (Exception ignored) {
                call.reject("下载或验证更新失败，尚未安装。请检查网络后重试。");
            }
        });
    }

    private void launch(PluginCall call, Intent intent, String result) {
        getActivity().runOnUiThread(() -> {
            try {
                if (!getActivity().getLifecycle().getCurrentState().isAtLeast(Lifecycle.State.RESUMED)) {
                    call.reject("请返回 Taye 后重试。");
                    return;
                }
                getActivity().startActivity(intent);
                JSObject response = new JSObject();
                response.put("result", result);
                call.resolve(response);
            } catch (RuntimeException ignored) {
                call.reject("无法打开 Android 安装设置，请检查系统限制。");
            }
        });
    }

    private File verifiedFile(Release target) throws Exception {
        File directory = new File(getContext().getCacheDir(), "taye-update");
        Files.createDirectories(directory.toPath());
        File apk = new File(directory, "taye-update.apk");
        if (target.equals(downloaded) && apk.isFile()) {
            verifyArchive(apk, target);
            return apk;
        }
        downloaded = null;
        Files.deleteIfExists(apk.toPath());
        // Keep incomplete content outside the provider's directory.
        File partial = new File(getContext().getCacheDir(), "taye-update-unverified.apk");
        Files.deleteIfExists(partial.toPath());
        try {
            HttpsURLConnection connection = request(target.url);
            try {
                long length = requireSizeAndStatus(connection, TayeUpdatePolicy.MAX_APK);
                if (target.size != null && length >= 0 && length != target.size) throw new IOException("Size mismatch");
                MessageDigest digest = MessageDigest.getInstance("SHA-256");
                long count;
                try (InputStream input = connection.getInputStream();
                     DigestOutputStream out = new DigestOutputStream(new FileOutputStream(partial), digest)) {
                    long limit = target.size == null ? TayeUpdatePolicy.MAX_APK : target.size;
                    count = TayeUpdatePolicy.copyBounded(input, out, limit, deadline(180));
                }
                if (count == 0 || length >= 0 && count != length || target.size != null && count != target.size ||
                    !MessageDigest.isEqual(digest.digest(), hex(target.sha256))) throw new IOException("Invalid APK");
            } finally {
                connection.disconnect();
            }
            verifyArchive(partial, target);
            Files.move(partial.toPath(), apk.toPath(), StandardCopyOption.ATOMIC_MOVE);
            downloaded = target;
            return apk;
        } finally {
            Files.deleteIfExists(partial.toPath());
        }
    }

    private void verifyArchive(File apk, Release target) throws Exception {
        PackageInfo current = currentPackage();
        PackageInfo candidate = getContext().getPackageManager().getPackageArchiveInfo(apk.getAbsolutePath(), signingFlag());
        if (candidate == null || !current.packageName.equals(candidate.packageName) ||
            version(candidate) != target.code || version(candidate) <= version(current) ||
            !signers(current).equals(signers(candidate))) throw new IOException("Unexpected APK identity");
    }

    private PackageInfo currentPackage() throws PackageManager.NameNotFoundException {
        return getContext().getPackageManager().getPackageInfo(getContext().getPackageName(), signingFlag());
    }

    @SuppressWarnings("deprecation")
    private static int signingFlag() {
        return Build.VERSION.SDK_INT >= 28 ? PackageManager.GET_SIGNING_CERTIFICATES : PackageManager.GET_SIGNATURES;
    }

    @SuppressWarnings("deprecation")
    private static long version(PackageInfo info) {
        return Build.VERSION.SDK_INT >= 28 ? info.getLongVersionCode() : info.versionCode;
    }

    @SuppressWarnings("deprecation")
    private static Set<Signature> signers(PackageInfo info) throws IOException {
        // Compare current signing identities, not a candidate's list of historical certificates.
        Signature[] signatures = Build.VERSION.SDK_INT >= 28
            ? (info.signingInfo == null ? null : info.signingInfo.getApkContentsSigners()) : info.signatures;
        if (signatures == null || signatures.length == 0) throw new IOException("Missing signer");
        return new HashSet<>(Arrays.asList(signatures));
    }

    private static HttpsURLConnection request(String url) throws IOException {
        HttpsURLConnection connection = (HttpsURLConnection) new URL(url).openConnection();
        connection.setInstanceFollowRedirects(false);
        connection.setConnectTimeout(8_000);
        connection.setReadTimeout(12_000);
        connection.setUseCaches(false);
        connection.setRequestProperty("Accept-Encoding", "identity");
        // Isolated from the WebView API client, with no app credentials or session headers.
        return connection;
    }

    private static long requireSizeAndStatus(HttpsURLConnection connection, long max) throws IOException {
        if (connection.getResponseCode() != 200) throw new IOException("Response status");
        long length = connection.getContentLengthLong();
        if (length == 0 || length > max) throw new IOException("Response size");
        return length;
    }

    private static long deadline(int seconds) {
        return System.nanoTime() + TimeUnit.SECONDS.toNanos(seconds);
    }

    private static byte[] hex(String digest) {
        byte[] result = new byte[32];
        for (int i = 0; i < result.length; i++) {
            result[i] = (byte) Integer.parseInt(digest.substring(2 * i, 2 * i + 2), 16);
        }
        return result;
    }

    private static Release parse(String json) throws IOException {
        try (JsonReader reader = new JsonReader(new StringReader(json))) {
            reader.setLenient(false);
            Set<String> fields = new HashSet<>();
            Long code = null, size = null;
            String name = null, notes = null, url = null, sha = null;
            reader.beginObject();
            while (reader.hasNext()) {
                String field = reader.nextName();
                if (!fields.add(field)) throw new IOException("Repeated manifest property");
                switch (field) {
                    case "versionCode" -> code = readInteger(reader);
                    case "sizeBytes" -> size = readInteger(reader);
                    case "versionName" -> name = readText(reader, 80);
                    case "notes" -> notes = readText(reader, 2000);
                    case "url" -> url = readText(reader, 220);
                    case "sha256" -> sha = readText(reader, 64);
                    default -> reader.skipValue();
                }
            }
            reader.endObject();
            if (reader.peek() != JsonToken.END_DOCUMENT || code == null || !TayeUpdatePolicy.validVersion(code) ||
                name == null || name.trim().isEmpty() || notes == null ||
                !TayeUpdatePolicy.validAsset(code.intValue(), url, sha, size)) throw new IOException("Invalid manifest");
            return new Release(code.intValue(), name, notes, url, sha, size);
        }
    }

    private static long readInteger(JsonReader reader) throws IOException {
        if (reader.peek() != JsonToken.NUMBER) throw new IOException("Expected number");
        String token = reader.nextString();
        if (!token.matches("[0-9]{1,10}")) throw new IOException("Expected integer");
        return Long.parseLong(token);
    }

    private static String readText(JsonReader reader, int max) throws IOException {
        if (reader.peek() != JsonToken.STRING) throw new IOException("Expected string");
        String value = reader.nextString();
        if (value.length() > max) throw new IOException("String limit");
        return value;
    }

    @Override
    protected void handleOnDestroy() {
        worker.shutdownNow();
    }
}
