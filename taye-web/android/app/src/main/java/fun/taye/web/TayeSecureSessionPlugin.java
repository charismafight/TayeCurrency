package fun.taye.web;

import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import android.util.AtomicFile;
import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileNotFoundException;
import java.io.FileOutputStream;
import java.io.IOException;
import java.net.URI;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.InvalidKeyException;
import java.security.KeyStore;
import java.security.UnrecoverableKeyException;
import java.util.Arrays;
import java.util.regex.Pattern;
import javax.crypto.BadPaddingException;
import javax.crypto.Cipher;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;

@CapacitorPlugin(name = "TayeSecureSession")
public class TayeSecureSessionPlugin extends Plugin {
    private static final String STORE = "AndroidKeyStore";
    private static final String KEY_ALIAS = "taye-refresh-session-v1";
    private static final String FILE_NAME = "taye-refresh-session-v1.enc";
    private static final int FORMAT = 1;
    private static final int IV_LENGTH = 12;
    private static final int TAG_LENGTH = 16;
    private static final int MAX_TOKEN_LENGTH = 4096;
    private static final int MAX_FILE_LENGTH = 1 + IV_LENGTH + TAG_LENGTH + MAX_TOKEN_LENGTH;
    private static final Pattern TOKEN = Pattern.compile("[A-Za-z0-9_-]{32,4096}");

    private AtomicFile vault() {
        return new AtomicFile(new File(getContext().getNoBackupFilesDir(), FILE_NAME));
    }

    private KeyStore keystore() throws GeneralSecurityException, IOException {
        KeyStore store = KeyStore.getInstance(STORE);
        store.load(null);
        return store;
    }

    private SecretKey lookup(KeyStore store) throws GeneralSecurityException {
        return (SecretKey) store.getKey(KEY_ALIAS, null);
    }

    private SecretKey createKey() throws GeneralSecurityException {
        KeyGenerator generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, STORE);
        generator.init(new KeyGenParameterSpec.Builder(KEY_ALIAS,
            KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT)
            .setKeySize(256)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
            .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
            .setRandomizedEncryptionRequired(true)
            .build());
        return generator.generateKey();
    }

    private static Cipher cipher() throws GeneralSecurityException {
        return Cipher.getInstance("AES/GCM/NoPadding");
    }

    private byte[] aad(String scope) {
        // The same APK id can be updated to a different API. That API must not receive an old token.
        URI endpoint = scope == null || scope.length() > 256 ? null : URI.create(scope);
        if (endpoint == null || !"https".equals(endpoint.getScheme()) || endpoint.getHost() == null ||
            endpoint.getRawUserInfo() != null || endpoint.getRawQuery() != null || endpoint.getRawFragment() != null) {
            throw new IllegalArgumentException("Invalid session scope");
        }
        return (getContext().getPackageName() + "|" + FILE_NAME + "|" + scope)
            .getBytes(StandardCharsets.UTF_8);
    }

    private static boolean hasFile(AtomicFile file) {
        File base = file.getBaseFile();
        return base.exists() || new File(base.getPath() + ".new").exists() ||
            new File(base.getPath() + ".bak").exists();
    }

    // Erase both the ciphertext and the key on logout. If one deletion mechanism fails,
    // the other still prevents recovery. Never return success while both persist.
    private boolean erase(AtomicFile file) {
        boolean keyGone = false;
        try {
            KeyStore store = keystore();
            store.deleteEntry(KEY_ALIAS);
            keyGone = !store.containsAlias(KEY_ALIAS);
        } catch (GeneralSecurityException | IOException | RuntimeException ignored) {}
        try {
            file.delete();
            return keyGone || !hasFile(file);
        } catch (RuntimeException ignored) {
            return keyGone;
        }
    }

    private void invalidated(AtomicFile file, PluginCall call) {
        if (erase(file)) call.resolve(new JSObject());
        else call.reject("Could not remove the device session", "VAULT_ERROR");
    }

    @PluginMethod
    public synchronized void read(PluginCall call) {
        AtomicFile file = vault();
        byte[] plain = null;
        try {
            byte[] binding = aad(call.getString("scope"));
            byte[] stored = new byte[MAX_FILE_LENGTH + 1];
            int length = 0;
            try (FileInputStream input = file.openRead()) {
                while (length < stored.length) {
                    int n = input.read(stored, length, stored.length - length);
                    if (n < 0) break;
                    length += n;
                }
            } catch (FileNotFoundException missing) {
                if (hasFile(file)) throw missing;
                call.resolve(new JSObject());
                return;
            }
            if (length <= 1 + IV_LENGTH + TAG_LENGTH || length > MAX_FILE_LENGTH || stored[0] != FORMAT) {
                invalidated(file, call);
                return;
            }
            SecretKey key = lookup(keystore());
            if (key == null) {
                invalidated(file, call);
                return;
            }
            Cipher decryption = cipher();
            decryption.init(Cipher.DECRYPT_MODE, key, new GCMParameterSpec(128, stored, 1, IV_LENGTH));
            decryption.updateAAD(binding);
            plain = decryption.doFinal(stored, 1 + IV_LENGTH, length - 1 - IV_LENGTH);
            String token = new String(plain, StandardCharsets.US_ASCII);
            if (!TOKEN.matcher(token).matches()) {
                invalidated(file, call);
                return;
            }
            JSObject payload = new JSObject();
            payload.put("token", token);
            call.resolve(payload);
        } catch (BadPaddingException | InvalidKeyException | UnrecoverableKeyException obsolete) {
            invalidated(file, call);
        } catch (GeneralSecurityException | IOException | RuntimeException failed) {
            call.reject("Could not read the device session", "VAULT_ERROR");
        } finally {
            if (plain != null) Arrays.fill(plain, (byte) 0);
        }
    }

    @PluginMethod
    public synchronized void write(PluginCall call) {
        String token = call.getString("token");
        if (token == null || !TOKEN.matcher(token).matches()) {
            call.reject("Invalid device session", "VAULT_INPUT");
            return;
        }
        AtomicFile file = vault();
        byte[] plain = token.getBytes(StandardCharsets.US_ASCII);
        try {
            byte[] binding = aad(call.getString("scope"));
            KeyStore store = keystore();
            Cipher encryption = cipher();
            try {
                SecretKey key = lookup(store);
                encryption.init(Cipher.ENCRYPT_MODE, key == null ? createKey() : key);
            } catch (InvalidKeyException | UnrecoverableKeyException obsolete) {
                if (!erase(file)) throw obsolete;
                encryption = cipher();
                encryption.init(Cipher.ENCRYPT_MODE, createKey());
            }
            encryption.updateAAD(binding);
            byte[] nonce = encryption.getIV();
            if (nonce == null || nonce.length != IV_LENGTH) throw new GeneralSecurityException("Invalid nonce");
            byte[] sealed = encryption.doFinal(plain);
            FileOutputStream output = file.startWrite();
            try {
                output.write(FORMAT);
                output.write(nonce);
                output.write(sealed);
                file.finishWrite(output);
            } catch (IOException | RuntimeException failed) {
                file.failWrite(output);
                throw failed;
            }
            // AtomicFile can only log certain disk/rename failures. Verify the committed
            // ciphertext so the UI never claims that a failed save will survive restart.
            byte[] verified = new byte[sealed.length];
            try (FileInputStream input = file.openRead()) {
                if (input.read() != FORMAT) throw new IOException("Vault commit failed");
                for (byte item : nonce) {
                    if (input.read() != Byte.toUnsignedInt(item)) throw new IOException("Vault commit failed");
                }
                int count = 0;
                while (count < verified.length) {
                    int n = input.read(verified, count, verified.length - count);
                    if (n < 0) break;
                    count += n;
                }
                if (count != verified.length || input.read() != -1 || !Arrays.equals(sealed, verified)) {
                    throw new IOException("Vault commit failed");
                }
            }
            call.resolve();
        } catch (GeneralSecurityException | IOException | RuntimeException failed) {
            call.reject("Could not save the device session", "VAULT_ERROR");
        } finally {
            Arrays.fill(plain, (byte) 0);
        }
    }

    @PluginMethod
    public synchronized void clear(PluginCall call) {
        if (erase(vault())) call.resolve();
        else call.reject("Could not remove the device session", "VAULT_ERROR");
    }
}
