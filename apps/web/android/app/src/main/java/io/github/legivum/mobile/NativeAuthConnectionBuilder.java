package io.github.legivum.mobile;

import android.net.Uri;

import androidx.annotation.NonNull;

import net.openid.appauth.connectivity.ConnectionBuilder;

import java.io.IOException;
import java.net.HttpURLConnection;
import java.net.URL;

/** Applies the APK's debug loopback policy to AppAuth's direct token requests. */
final class NativeAuthConnectionBuilder implements ConnectionBuilder {
    private final boolean debuggable;

    NativeAuthConnectionBuilder(boolean debuggable) {
        this.debuggable = debuggable;
    }

    @NonNull
    @Override
    public HttpURLConnection openConnection(@NonNull Uri uri) throws IOException {
        return openConnection(new URL(uri.toString()));
    }

    HttpURLConnection openConnection(URL url) throws IOException {
        boolean debugLoopback = debuggable && "http".equals(url.getProtocol()) &&
            ("localhost".equalsIgnoreCase(url.getHost()) || "127.0.0.1".equals(url.getHost()));
        if (url.getUserInfo() != null || !("https".equals(url.getProtocol()) || debugLoopback)) {
            // AppAuth handles IOException as an authorization failure; unchecked exceptions
            // escape its background token task and terminate the application.
            throw new IOException("The authorization connection is not permitted.");
        }

        HttpURLConnection connection = (HttpURLConnection) url.openConnection();
        connection.setConnectTimeout(15_000);
        connection.setReadTimeout(10_000);
        // Never forward a code, verifier or refresh token to a redirect destination.
        connection.setInstanceFollowRedirects(false);
        return connection;
    }
}
