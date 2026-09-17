package io.github.legivum.mobile;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertThrows;
import static org.junit.Assert.assertTrue;

import android.content.SharedPreferences;

import java.util.HashMap;
import java.util.Map;

import org.junit.Test;

public final class NativeAuthPluginTest {
    @Test
    public void normalizesHttpsOriginWithoutPathsOrCredentials() {
        assertEquals(
            "https://books.example:8443",
            NativeAuthPlugin.normalizeInstanceOrigin(" HTTPS://BOOKS.EXAMPLE:8443/ ", false));
        assertThrows(
            IllegalArgumentException.class,
            () -> NativeAuthPlugin.normalizeInstanceOrigin("https://user@books.example", false));
        assertThrows(
            IllegalArgumentException.class,
            () -> NativeAuthPlugin.normalizeInstanceOrigin("https://books.example/subpath", false));
    }

    @Test
    public void permitsOnlyDebugLoopbackCleartext() {
        assertEquals(
            "http://127.0.0.1:8080",
            NativeAuthPlugin.normalizeInstanceOrigin("http://127.0.0.1:8080", true));
        assertEquals(
            "http://localhost:8080",
            NativeAuthPlugin.normalizeInstanceOrigin("http://LOCALHOST:8080/", true));
        assertThrows(
            IllegalArgumentException.class,
            () -> NativeAuthPlugin.normalizeInstanceOrigin("http://127.0.0.1:8080", false));
        assertThrows(
            IllegalArgumentException.class,
            () -> NativeAuthPlugin.normalizeInstanceOrigin("http://192.168.1.20:8080", true));
    }

    @Test
    public void invalidatesCallbacksCapturedBeforeLogoutOrInstanceChange() {
        CredentialContextVersion context = new CredentialContextVersion();
        long captured = context.snapshot();

        assertEquals(true, context.isCurrent(captured));

        context.invalidate();

        assertEquals(false, context.isCurrent(captured));
        assertEquals(true, context.isCurrent(context.snapshot()));
    }

    @Test
    public void acceptsOnlyTheActualPrivateUseCallbackPath() {
        assertTrue(NativeAuthPlugin.isExpectedCallbackUri(
            "io.github.legivum.mobile:/oauth2redirect?code=abc&state=def"));
        assertFalse(NativeAuthPlugin.isExpectedCallbackUri(
            "io.github.legivum.mobile:/wrong?code=abc"));
        assertFalse(NativeAuthPlugin.isExpectedCallbackUri(
            "io.github.legivum.mobile://attacker/oauth2redirect?code=abc"));
        assertFalse(NativeAuthPlugin.isExpectedCallbackUri(
            "https://attacker.example/oauth2redirect?code=abc"));
    }

    @Test
    public void rejectsSamePathCallbackWithoutAnAuthorizationCode() {
        String callback = "io.github.legivum.mobile:/oauth2redirect?state=valid";
        assertFalse(NativeAuthPlugin.isAcceptableAuthorizationCallback(callback, null));
        assertFalse(NativeAuthPlugin.isAcceptableAuthorizationCallback(callback, "  "));
        assertTrue(NativeAuthPlugin.isAcceptableAuthorizationCallback(
            callback + "&code=abc", "abc"));
    }

    @Test
    public void clearsRefreshOnlyForDefinitiveInvalidGrant() {
        assertTrue(NativeAuthPlugin.isDefinitiveRefreshFailure(2, "invalid_grant"));
        assertFalse(NativeAuthPlugin.isDefinitiveRefreshFailure(1, null));
        assertFalse(NativeAuthPlugin.isDefinitiveRefreshFailure(2, "temporarily_unavailable"));
        assertFalse(NativeAuthPlugin.isDefinitiveRefreshFailure(2, null));
    }

    @Test
    public void failedCredentialDeletionNeverPersistsAChangedInstance() {
        Map<String, String> stored = new HashMap<>();
        stored.put("instance_origin", "https://old.example");
        SharedPreferences preferences = SecureRefreshTokenStoreTest.fakePreferences(stored, true);

        assertThrows(IllegalStateException.class, () ->
            NativeAuthPlugin.persistInstanceOrigin(
                preferences,
                "https://new.example",
                () -> { throw new IllegalStateException("failed commit"); }));
        assertEquals("https://old.example", stored.get("instance_origin"));
    }
}
