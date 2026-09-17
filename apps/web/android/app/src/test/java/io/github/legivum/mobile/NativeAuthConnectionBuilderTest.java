package io.github.legivum.mobile;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertThrows;
import static org.junit.Assert.assertTrue;

import java.io.IOException;
import java.net.HttpURLConnection;
import java.net.URL;

import javax.net.ssl.HttpsURLConnection;

import org.junit.Test;

public final class NativeAuthConnectionBuilderTest {
    @Test
    public void permitsDebugLoopbackTokenRequestsWithBoundedIoAndNoRedirects() throws Exception {
        for (String host : new String[] { "localhost", "127.0.0.1" }) {
            HttpURLConnection connection = new NativeAuthConnectionBuilder(true)
                .openConnection(new URL("http://" + host + ":8080/connect/token"));
            assertEquals(15_000, connection.getConnectTimeout());
            assertEquals(10_000, connection.getReadTimeout());
            assertFalse(connection.getInstanceFollowRedirects());
            connection.disconnect();
        }
    }

    @Test
    public void rejectsEveryCleartextOriginInReleaseAsRecoverableIoFailure() throws Exception {
        for (String host : new String[] { "localhost", "127.0.0.1", "192.168.1.20", "books.example" }) {
            URL url = new URL("http://" + host + ":8080/connect/token");
            assertThrows(IOException.class, () -> new NativeAuthConnectionBuilder(false).openConnection(url));
        }
    }

    @Test
    public void explicitConsentAllowsPrivateLanButRejectsPublicRemoteOrHostnames() throws Exception {
        HttpURLConnection local = new NativeAuthConnectionBuilder(false, () -> true)
            .openConnection(new URL("http://192.168.1.29:8080/connect/token"));
        assertFalse(local.getInstanceFollowRedirects());
        local.disconnect();
        for (String authority : new String[] {
            "8.8.8.8", "books.example", "localhost.example", "127.0.0.1.example",
            "localhost@books.example", "user@localhost", "127.1", "[::1]"
        }) {
            URL url = new URL("http://" + authority + "/connect/token");
            assertThrows(IOException.class, () ->
                new NativeAuthConnectionBuilder(true, () -> true).openConnection(url));
        }
    }

    @Test
    public void preservesPlatformTlsAndDisablesRedirectsInBothVariants() throws Exception {
        for (boolean debug : new boolean[] { false, true }) {
            HttpURLConnection connection = new NativeAuthConnectionBuilder(debug)
                .openConnection(new URL("https://books.example/connect/token"));
            assertTrue(connection instanceof HttpsURLConnection);
            assertFalse(connection.getInstanceFollowRedirects());
            connection.disconnect();
        }
    }
}
