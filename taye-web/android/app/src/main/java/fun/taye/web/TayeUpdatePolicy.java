package fun.taye.web;

import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;

final class TayeUpdatePolicy {
    static final String ROOT = "https://taye.kind-knowledge.top:40443/updates/";
    static final int MAX_VERSION = 2_100_000_000;
    static final long MAX_MANIFEST = 16 * 1024;
    static final long MAX_APK = 128L * 1024 * 1024;

    static boolean validVersion(long version) { return version >= 1 && version <= MAX_VERSION; }

    static boolean validAsset(int version, String url, String sha256, Long size) {
        return validVersion(version) && (ROOT + "taye-" + version + ".apk").equals(url) &&
            sha256 != null && sha256.matches("[0-9a-fA-F]{64}") &&
            (size == null || size > 0 && size <= MAX_APK);
    }

    static long copyBounded(InputStream input, OutputStream output, long limit, long deadlineNanos) throws IOException {
        byte[] buffer = new byte[16 * 1024];
        long written = 0;
        while (true) {
            if (System.nanoTime() - deadlineNanos >= 0) throw new IOException("Timeout");
            int count = input.read(buffer);
            if (count < 0) return written;
            if (count > limit - written) throw new IOException("Size limit");
            output.write(buffer, 0, count);
            written += count;
        }
    }

    private TayeUpdatePolicy() {}
}
