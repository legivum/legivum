package io.github.legivum.mobile;

import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertThrows;
import static org.junit.Assert.assertTrue;

import android.content.SharedPreferences;

import java.lang.reflect.Proxy;
import java.util.HashMap;
import java.util.Map;

import org.junit.Test;

public final class SecureRefreshTokenStoreTest {
    @Test
    public void failedCommitDoesNotClaimEncryptedCredentialWasCleared() {
        Map<String, String> stored = new HashMap<>();
        stored.put("refresh_token_ciphertext", "ciphertext");
        stored.put("refresh_token_iv", "iv");
        SharedPreferences preferences = fakePreferences(stored, false);
        SecureRefreshTokenStore tokenStore = new SecureRefreshTokenStore(preferences);

        assertThrows(IllegalStateException.class, tokenStore::clear);
        assertTrue(tokenStore.hasToken());
    }

    @Test
    public void successfulCommitClearsBothEncryptedCredentialParts() {
        Map<String, String> stored = new HashMap<>();
        stored.put("refresh_token_ciphertext", "ciphertext");
        stored.put("refresh_token_iv", "iv");
        SecureRefreshTokenStore tokenStore = new SecureRefreshTokenStore(
            fakePreferences(stored, true));

        tokenStore.clear();

        assertFalse(tokenStore.hasToken());
    }

    static SharedPreferences fakePreferences(Map<String, String> stored, boolean commitSucceeds) {
        Map<String, String> changes = new HashMap<>();
        Map<String, Boolean> storedBooleans = new HashMap<>();
        Map<String, Boolean> booleanChanges = new HashMap<>();
        SharedPreferences.Editor editor = (SharedPreferences.Editor) Proxy.newProxyInstance(
            SharedPreferences.Editor.class.getClassLoader(),
            new Class<?>[] { SharedPreferences.Editor.class },
            (proxy, method, arguments) -> {
                if ("remove".equals(method.getName())) {
                    changes.put((String) arguments[0], null);
                    return proxy;
                }
                if ("putString".equals(method.getName())) {
                    changes.put((String) arguments[0], (String) arguments[1]);
                    return proxy;
                }
                if ("putBoolean".equals(method.getName())) {
                    booleanChanges.put((String) arguments[0], (Boolean) arguments[1]);
                    return proxy;
                }
                if ("commit".equals(method.getName())) {
                    if (commitSucceeds) {
                        for (Map.Entry<String, String> change : changes.entrySet()) {
                            if (change.getValue() == null) {
                                stored.remove(change.getKey());
                            } else {
                                stored.put(change.getKey(), change.getValue());
                            }
                        }
                        storedBooleans.putAll(booleanChanges);
                    }
                    changes.clear();
                    booleanChanges.clear();
                    return commitSucceeds;
                }
                throw new UnsupportedOperationException(method.getName());
            });
        return (SharedPreferences) Proxy.newProxyInstance(
            SharedPreferences.class.getClassLoader(),
            new Class<?>[] { SharedPreferences.class },
            (proxy, method, arguments) -> {
                if ("contains".equals(method.getName())) {
                    return stored.containsKey(arguments[0]);
                }
                if ("getString".equals(method.getName())) {
                    return stored.getOrDefault(arguments[0], (String) arguments[1]);
                }
                if ("getBoolean".equals(method.getName())) {
                    return storedBooleans.getOrDefault(arguments[0], (Boolean) arguments[1]);
                }
                if ("edit".equals(method.getName())) {
                    return editor;
                }
                throw new UnsupportedOperationException(method.getName());
            });
    }
}
