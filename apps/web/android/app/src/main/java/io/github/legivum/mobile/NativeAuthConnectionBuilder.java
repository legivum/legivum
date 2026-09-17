package io.github.legivum.mobile;

import android.net.Uri;

import androidx.annotation.NonNull;

import net.openid.appauth.connectivity.ConnectionBuilder;

import java.io.IOException;
import java.net.HttpURLConnection;
import java.net.URL;
import java.util.function.BooleanSupplier;

/** Applies loopback and explicit private-LAN policy to AppAuth token requests. */
final class NativeAuthConnectionBuilder implements ConnectionBuilder {
    private final boolean debuggable;
    private final BooleanSupplier allowInsecurePrivateLan;

    NativeAuthConnectionBuilder(boolean debuggable) {
        this(debuggable, () -> false);
    }

    NativeAuthConnectionBuilder(boolean debuggable, BooleanSupplier allowInsecurePrivateLan) {
        this.debuggable = debuggable;
        this.allowInsecurePrivateLan = allowInsecurePrivateLan;
    }

    @NonNull
    @Override
    public HttpURLConnection openConnection(@NonNull Uri uri) throws IOException {
        return openConnection(new URL(uri.toString()));
    }

    HttpURLConnection openConnection(URL url) throws IOException {
        boolean debugLoopback = debuggable && "http".equals(url.getProtocol()) &&
            ("localhost".equalsIgnoreCase(url.getHost()) || "127.0.0.1".equals(url.getHost()));
        boolean explicitPrivateLan = "http".equals(url.getProtocol()) &&
            allowInsecurePrivateLan.getAsBoolean() && isPrivateIpv4(url.getHost());
        if (url.getUserInfo() != null ||
            !("https".equals(url.getProtocol()) || debugLoopback || explicitPrivateLan)) {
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

    static boolean isPrivateIpv4(String host) {
        if (host == null) return false;
        String[] parts = host.split("\\.", -1);
        if (parts.length != 4) return false;
        int[] octets = new int[4];
        try {
            for (int index = 0; index < parts.length; index++) {
                if (parts[index].isEmpty() ||
                    (parts[index].length() > 1 && parts[index].startsWith("0"))) return false;
                octets[index] = Integer.parseInt(parts[index]);
                if (octets[index] < 0 || octets[index] > 255) return false;
            }
        } catch (NumberFormatException exception) {
            return false;
        }
        return octets[0] == 10 ||
            (octets[0] == 172 && octets[1] >= 16 && octets[1] <= 31) ||
            (octets[0] == 192 && octets[1] == 168);
    }
}
