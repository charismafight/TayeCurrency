package fun.taye.web;

import static org.junit.Assert.*;
import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.util.concurrent.TimeUnit;
import org.junit.Test;

public final class TayeUpdatePolicyTest {
    private static final String HASH = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static final String FILE = TayeUpdatePolicy.ROOT + "taye-3.apk";

    @Test public void acceptsOnlyCanonicalVersionedAsset() {
        assertTrue(TayeUpdatePolicy.validAsset(3, FILE, HASH, null));
        assertTrue(TayeUpdatePolicy.validAsset(3, FILE, HASH, 1024L));
        for (String url : new String[] { FILE + "?x", FILE + "#x", FILE.replace("https://", "http://"),
            FILE.replace("40443", "443"), FILE.replace("taye.", "example."),
            FILE.replace("taye-3", "taye-4"), FILE.replace("updates/", "updates/%2e/"), "taye-3.apk" }) {
            assertFalse(url, TayeUpdatePolicy.validAsset(3, url, HASH, null));
        }
    }

    @Test public void rejectsInvalidVersionSizeAndDigest() {
        assertFalse(TayeUpdatePolicy.validVersion(0));
        assertTrue(TayeUpdatePolicy.validVersion(2_100_000_000));
        assertFalse(TayeUpdatePolicy.validVersion(2_100_000_001));
        assertFalse(TayeUpdatePolicy.validAsset(3, FILE, HASH, 0L));
        assertFalse(TayeUpdatePolicy.validAsset(3, FILE, HASH, TayeUpdatePolicy.MAX_APK + 1));
        assertFalse(TayeUpdatePolicy.validAsset(3, FILE, HASH.substring(1), null));
        assertFalse(TayeUpdatePolicy.validAsset(3, FILE, "z" + HASH.substring(1), null));
    }

    @Test public void streamsExactSizeAndRejectsOversize() throws Exception {
        byte[] data = new byte[] {1, 2, 3};
        ByteArrayOutputStream output = new ByteArrayOutputStream();
        long deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(10);
        assertEquals(3L, TayeUpdatePolicy.copyBounded(new ByteArrayInputStream(data), output, 3, deadline));
        assertArrayEquals(data, output.toByteArray());
        output.reset();
        assertThrows(IOException.class, () -> TayeUpdatePolicy.copyBounded(new ByteArrayInputStream(data), output, 2, deadline));
        assertEquals(0, output.size());
    }

    @Test public void rejectsExpiredDeadlineBeforeWriting() {
        ByteArrayOutputStream output = new ByteArrayOutputStream();
        assertThrows(IOException.class, () -> TayeUpdatePolicy.copyBounded(new ByteArrayInputStream(new byte[] {1}),
            output, 1, System.nanoTime() - 1));
        assertEquals(0, output.size());
    }
}
