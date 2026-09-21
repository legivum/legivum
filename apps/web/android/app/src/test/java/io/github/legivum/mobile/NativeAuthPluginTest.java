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
    public void webViewHttpRequiresConsentAndAnExactPrivateOrigin() {
        assertTrue(NativeAuthPlugin.permitsPrivateLanWebViewHttp("http://192.168.1.29:8080", true));
        assertFalse(NativeAuthPlugin.permitsPrivateLanWebViewHttp("http://192.168.1.29:8080", false));
        assertFalse(NativeAuthPlugin.permitsPrivateLanWebViewHttp(null, true));
        assertFalse(NativeAuthPlugin.permitsPrivateLanWebViewHttp("https://books.example", true));
        assertFalse(NativeAuthPlugin.permitsPrivateLanWebViewHttp("http://8.8.8.8", true));
        assertFalse(NativeAuthPlugin.permitsPrivateLanWebViewHttp("http://books.example", true));
        assertFalse(NativeAuthPlugin.permitsPrivateLanWebViewHttp("http://user@192.168.1.29", true));
        assertFalse(NativeAuthPlugin.permitsPrivateLanWebViewHttp("http://192.168.1.29/path", true));
    }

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
    public void privateLanHttpRequiresExplicitConsentInEveryBuild() {
        assertEquals(
            "http://192.168.1.29:8080",
            NativeAuthPlugin.normalizeInstanceOrigin("http://192.168.1.29:8080", false, true));
        assertThrows(IllegalArgumentException.class, () ->
            NativeAuthPlugin.normalizeInstanceOrigin("http://192.168.1.29:8080", true, false));
        assertThrows(IllegalArgumentException.class, () ->
            NativeAuthPlugin.normalizeInstanceOrigin("http://8.8.8.8:8080", true, true));
        assertThrows(IllegalArgumentException.class, () ->
            NativeAuthPlugin.normalizeInstanceOrigin("http://books.example:8080", true, true));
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

    @Test
    public void persistsPrivateLanConsentTogetherWithTheOrigin() {
        Map<String, String> stored = new HashMap<>();
        SharedPreferences preferences = SecureRefreshTokenStoreTest.fakePreferences(stored, true);
        int[] clearCount = { 0 };

        assertTrue(NativeAuthPlugin.persistInstanceOrigin(
            preferences,
            "http://192.168.1.29:8080",
            true,
            () -> clearCount[0]++));

        assertEquals("http://192.168.1.29:8080", stored.get("instance_origin"));
        assertTrue(preferences.getBoolean("allow_insecure_http", false));
        assertEquals(1, clearCount[0]);
    }
}
