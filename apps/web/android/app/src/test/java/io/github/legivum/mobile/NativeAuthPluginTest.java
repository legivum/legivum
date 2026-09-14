package io.github.legivum.mobile;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertThrows;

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
}
