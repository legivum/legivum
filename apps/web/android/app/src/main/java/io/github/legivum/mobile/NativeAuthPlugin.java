package io.github.legivum.mobile;

import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.ApplicationInfo;
import android.net.Uri;
import android.webkit.WebSettings;

import androidx.activity.result.ActivityResult;

import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.ActivityCallback;
import com.getcapacitor.annotation.CapacitorPlugin;

import net.openid.appauth.AppAuthConfiguration;
import net.openid.appauth.AuthorizationException;
import net.openid.appauth.AuthorizationRequest;
import net.openid.appauth.AuthorizationResponse;
import net.openid.appauth.AuthorizationService;
import net.openid.appauth.AuthorizationServiceConfiguration;
import net.openid.appauth.GrantTypeValues;
import net.openid.appauth.ResponseTypeValues;
import net.openid.appauth.TokenRequest;
import net.openid.appauth.TokenResponse;

import java.net.HttpURLConnection;
import java.net.URI;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

@CapacitorPlugin(name = "NativeAuth")
public final class NativeAuthPlugin extends Plugin {
    private static final String CLIENT_ID = "legivum-android";
    private static final String REDIRECT_URI = "io.github.legivum.mobile:/oauth2redirect";
    private static final String SCOPE = "legivum.api offline_access";
    private static final String PREFERENCES = "legivum.native.configuration.v1";
    private static final String INSTANCE_ORIGIN = "instance_origin";
    private static final String ALLOW_INSECURE_HTTP = "allow_insecure_http";
    private static final long EXPIRY_MARGIN_MS = 30_000L;

    private final ExecutorService ioExecutor = Executors.newSingleThreadExecutor();
    private final List<PluginCall> pendingTokenCalls = new ArrayList<>();
    private final CredentialContextVersion credentialContextVersion = new CredentialContextVersion();
    private AuthorizationService authorizationService;
    private SecureRefreshTokenStore refreshTokenStore;
    private SharedPreferences preferences;
    private String accessToken;
    private long accessTokenExpiryMillis;
    private boolean refreshInProgress;

    @Override
    public void load() {
        Context context = getContext();
        preferences = context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE);
        AppAuthConfiguration configuration = new AppAuthConfiguration.Builder()
            .setConnectionBuilder(new NativeAuthConnectionBuilder(
                isDebuggable(),
                () -> preferences.getBoolean(ALLOW_INSECURE_HTTP, false)))
            .build();
        authorizationService = new AuthorizationService(context, configuration);
        refreshTokenStore = new SecureRefreshTokenStore(context);
    }

    @Override
    protected void handleOnDestroy() {
        synchronized (this) {
            credentialContextVersion.invalidate();
            accessToken = null;
            accessTokenExpiryMillis = 0;
        }
        authorizationService.dispose();
        ioExecutor.shutdownNow();
    }

    @PluginMethod
    public void getConfiguration(PluginCall call) {
        String origin = preferences.getString(INSTANCE_ORIGIN, null);
        JSObject result = new JSObject();
        if (origin != null) {
            result.put("instanceOrigin", origin);
        }
        result.put("hasRefreshToken", refreshTokenStore.hasToken());
        applyWebViewTransportPolicy(() -> call.resolve(result));
    }

    @PluginMethod
    public void configureInstance(PluginCall call) {
        String candidate = call.getString("instanceUrl");
        boolean allowInsecureHttp = call.getData().optBoolean("allowInsecureHttp", false);
        final String origin;
        try {
            origin = normalizeInstanceOrigin(candidate, isDebuggable(), allowInsecureHttp);
        } catch (IllegalArgumentException exception) {
            call.reject(
                "Enter HTTPS, or explicitly allow HTTP for a private IPv4 address.",
                "INVALID_INSTANCE");
            return;
        }

        ioExecutor.execute(() -> {
            if (!isReady(origin)) {
                call.reject("The Legivum instance is not ready.", "INSTANCE_UNAVAILABLE");
                return;
            }

            final boolean saved;
            try {
                saved = persistInstanceOrigin(
                    preferences,
                    origin,
                    allowInsecureHttp,
                    this::clearTokens);
            } catch (IllegalStateException exception) {
                call.reject("Stored credentials could not be cleared.", "STORAGE_ERROR");
                return;
            }
            if (!saved) {
                call.reject("The instance address could not be saved.", "STORAGE_ERROR");
                return;
            }
            JSObject result = new JSObject();
            result.put("instanceOrigin", origin);
            applyWebViewTransportPolicy(() -> call.resolve(result));
        });
    }

    @PluginMethod
    public void disconnectInstance(PluginCall call) {
        try {
            clearTokens();
        } catch (IllegalStateException exception) {
            call.reject("Stored credentials could not be cleared.", "STORAGE_ERROR");
            return;
        }
        if (!preferences.edit()
            .remove(INSTANCE_ORIGIN)
            .remove(ALLOW_INSECURE_HTTP)
            .commit()) {
            call.reject("The instance address could not be removed.", "STORAGE_ERROR");
            return;
        }
        applyWebViewTransportPolicy(call::resolve);
    }

    private void applyWebViewTransportPolicy(Runnable completed) {
        getActivity().runOnUiThread(() -> {
            boolean allowed = permitsPrivateLanWebViewHttp(
                preferences.getString(INSTANCE_ORIGIN, null),
                preferences.getBoolean(ALLOW_INSECURE_HTTP, false));
            getBridge().getWebView().getSettings().setMixedContentMode(
                allowed ? WebSettings.MIXED_CONTENT_ALWAYS_ALLOW
                    : WebSettings.MIXED_CONTENT_NEVER_ALLOW);
            completed.run();
        });
    }

    static boolean permitsPrivateLanWebViewHttp(String origin, boolean consent) {
        if (!consent || origin == null) return false;
        try {
            URI uri = URI.create(origin);
            return "http".equals(uri.getScheme())
                && origin.equals(normalizeInstanceOrigin(origin, false, true));
        } catch (IllegalArgumentException exception) {
            return false;
        }
    }

    @PluginMethod
    public synchronized void authorize(PluginCall call) {
        String origin = preferences.getString(INSTANCE_ORIGIN, null);
        if (origin == null) {
            call.reject("Configure an instance before signing in.", "INSTANCE_REQUIRED");
            return;
        }

        AuthorizationRequest request = new AuthorizationRequest.Builder(
            serviceConfiguration(origin),
            CLIENT_ID,
            ResponseTypeValues.CODE,
            Uri.parse(REDIRECT_URI))
            .setScope(SCOPE)
            .build();
        long contextVersion = credentialContextVersion.snapshot();
        Intent intent = authorizationService.getAuthorizationRequestIntent(request);
        call.getData().put("credentialContextVersion", contextVersion);
        call.getData().put("instanceOrigin", origin);
        startActivityForResult(call, intent, "handleAuthorizationResult");
    }

    @ActivityCallback
    private void handleAuthorizationResult(PluginCall call, ActivityResult activityResult) {
        if (call == null || activityResult.getData() == null) {
            if (call != null) {
                call.reject("Sign-in was cancelled.", "AUTH_CANCELLED");
            }
            return;
        }

        Intent data = activityResult.getData();
        AuthorizationResponse response = AuthorizationResponse.fromIntent(data);
        AuthorizationException exception = AuthorizationException.fromIntent(data);
        long contextVersion = call.getData().optLong("credentialContextVersion", -1L);
        String instanceOrigin = call.getData().optString("instanceOrigin", "");
        Uri actualCallback = data.getData();
        if (response == null || exception != null || actualCallback == null ||
            !isAcceptableAuthorizationCallback(
                actualCallback.toString(), response.authorizationCode) ||
            !REDIRECT_URI.equals(response.request.redirectUri.toString())) {
            call.reject("The authorization response was rejected.", "AUTH_REJECTED");
            return;
        }

        authorizationService.performTokenRequest(
            response.createTokenExchangeRequest(),
            (tokenResponse, tokenException) -> completeTokenRequest(
                call,
                tokenResponse,
                tokenException,
                contextVersion,
                instanceOrigin));
    }

    @PluginMethod
    public synchronized void getAccessToken(PluginCall call) {
        if (hasFreshAccessToken()) {
            call.resolve(accessTokenResult());
            return;
        }
        if (!refreshTokenStore.hasToken()) {
            call.resolve(unauthenticatedResult());
            return;
        }

        pendingTokenCalls.add(call);
        if (refreshInProgress) {
            return;
        }
        refreshInProgress = true;
        long contextVersion = credentialContextVersion.snapshot();
        String origin = preferences.getString(INSTANCE_ORIGIN, null);

        final String refreshToken;
        try {
            refreshToken = refreshTokenStore.read();
        } catch (Exception exception) {
            finishPendingRefresh(
                null,
                "Stored credentials could not be read.",
                false,
                contextVersion,
                origin);
            return;
        }
        if (refreshToken == null || origin == null) {
            finishPendingRefresh(null, null, false, contextVersion, origin);
            return;
        }

        TokenRequest request = new TokenRequest.Builder(serviceConfiguration(origin), CLIENT_ID)
            .setGrantType(GrantTypeValues.REFRESH_TOKEN)
            .setRefreshToken(refreshToken)
            .setScope(SCOPE)
            .build();
        authorizationService.performTokenRequest(
            request,
            (response, exception) -> finishPendingRefresh(
                response,
                exception == null ? null : "Session renewal failed.",
                exception != null && isDefinitiveRefreshFailure(exception.type, exception.error),
                contextVersion,
                origin));
    }

    @PluginMethod
    public void logout(PluginCall call) {
        String origin = preferences.getString(INSTANCE_ORIGIN, null);
        String refreshToken = null;
        try {
            refreshToken = refreshTokenStore.read();
        } catch (Exception ignored) {
            // Clearing local credentials remains mandatory even when decryption fails.
        }
        String tokenToRevoke = refreshToken;
        try {
            clearTokens();
        } catch (IllegalStateException exception) {
            call.reject("Stored credentials could not be cleared.", "STORAGE_ERROR");
            return;
        }

        if (origin == null || tokenToRevoke == null) {
            call.resolve();
            return;
        }
        ioExecutor.execute(() -> {
            revokeBestEffort(origin, tokenToRevoke);
            call.resolve();
        });
    }

    private synchronized void completeTokenRequest(
        PluginCall call,
        TokenResponse response,
        AuthorizationException exception,
        long contextVersion,
        String instanceOrigin) {
        if (!isCredentialContextCurrent(contextVersion, instanceOrigin)) {
            call.reject("The authentication context changed.", "AUTH_CONTEXT_CHANGED");
            return;
        }
        if (response == null || exception != null || response.accessToken == null || response.refreshToken == null) {
            call.reject("Sign-in could not be completed.", "TOKEN_EXCHANGE_FAILED");
            return;
        }
        try {
            refreshTokenStore.write(response.refreshToken);
        } catch (Exception storageException) {
            try {
                clearTokens();
            } catch (IllegalStateException ignored) {
                // Do not claim secure deletion on a failed storage commit.
            }
            call.reject("Credentials could not be stored securely.", "STORAGE_ERROR");
            return;
        }
        rememberAccessToken(response);
        call.resolve(accessTokenResult());
    }

    private synchronized void finishPendingRefresh(
        TokenResponse response,
        String error,
        boolean definitiveFailure,
        long contextVersion,
        String instanceOrigin) {
        List<PluginCall> calls = new ArrayList<>(pendingTokenCalls);
        pendingTokenCalls.clear();
        refreshInProgress = false;

        if (!isCredentialContextCurrent(contextVersion, instanceOrigin)) {
            JSObject result = unauthenticatedResult();
            for (PluginCall call : calls) {
                call.resolve(result);
            }
            return;
        }

        if (response == null || response.accessToken == null) {
            if (definitiveFailure) {
                try {
                    clearTokens();
                } catch (IllegalStateException exception) {
                    for (PluginCall call : calls) {
                        call.reject("Stored credentials could not be cleared.", "STORAGE_ERROR");
                    }
                    return;
                }
            }
            for (PluginCall call : calls) {
                if (error == null) {
                    call.resolve(unauthenticatedResult());
                } else {
                    call.reject(error, "REFRESH_FAILED");
                }
            }
            return;
        }

        if (response.refreshToken != null) {
            try {
                refreshTokenStore.write(response.refreshToken);
            } catch (Exception exception) {
                try {
                    clearTokens();
                } catch (IllegalStateException ignored) {
                    // The caller receives STORAGE_ERROR; credentials are not assumed deleted.
                }
                for (PluginCall call : calls) {
                    call.reject("Credentials could not be stored securely.", "STORAGE_ERROR");
                }
                return;
            }
        }
        rememberAccessToken(response);
        JSObject result = accessTokenResult();
        for (PluginCall call : calls) {
            call.resolve(result);
        }
    }

    private void rememberAccessToken(TokenResponse response) {
        accessToken = response.accessToken;
        accessTokenExpiryMillis = response.accessTokenExpirationTime == null
            ? System.currentTimeMillis() + 60_000L
            : response.accessTokenExpirationTime;
    }

    private boolean hasFreshAccessToken() {
        return accessToken != null && System.currentTimeMillis() + EXPIRY_MARGIN_MS < accessTokenExpiryMillis;
    }

    private JSObject accessTokenResult() {
        JSObject result = new JSObject();
        result.put("authenticated", true);
        result.put("accessToken", accessToken);
        result.put("expiresAtMillis", accessTokenExpiryMillis);
        return result;
    }

    private static JSObject unauthenticatedResult() {
        JSObject result = new JSObject();
        result.put("authenticated", false);
        return result;
    }

    private synchronized void clearTokens() {
        credentialContextVersion.invalidate();
        accessToken = null;
        accessTokenExpiryMillis = 0;
        refreshTokenStore.clear();
    }

    static boolean isExpectedCallbackUri(String candidate) {
        if (candidate == null) {
            return false;
        }
        try {
            URI uri = URI.create(candidate);
            return "io.github.legivum.mobile".equals(uri.getScheme()) &&
                uri.getRawAuthority() == null &&
                "/oauth2redirect".equals(uri.getRawPath()) &&
                uri.getRawFragment() == null;
        } catch (IllegalArgumentException exception) {
            return false;
        }
    }

    static boolean isAcceptableAuthorizationCallback(String candidate, String authorizationCode) {
        return isExpectedCallbackUri(candidate) &&
            authorizationCode != null && !authorizationCode.isBlank();
    }

    static boolean isDefinitiveRefreshFailure(int type, String error) {
        return type == AuthorizationException.TYPE_OAUTH_TOKEN_ERROR &&
            "invalid_grant".equals(error);
    }

    static boolean persistInstanceOrigin(
        SharedPreferences preferences,
        String origin,
        Runnable clearCredentials) {
        String previous = preferences.getString(INSTANCE_ORIGIN, null);
        if (!origin.equals(previous)) {
            clearCredentials.run();
        }
        return preferences.edit().putString(INSTANCE_ORIGIN, origin).commit();
    }

    static boolean persistInstanceOrigin(
        SharedPreferences preferences,
        String origin,
        boolean allowInsecureHttp,
        Runnable clearCredentials) {
        String previous = preferences.getString(INSTANCE_ORIGIN, null);
        boolean previousInsecureHttp = preferences.getBoolean(ALLOW_INSECURE_HTTP, false);
        if (!origin.equals(previous) || allowInsecureHttp != previousInsecureHttp) {
            clearCredentials.run();
        }
        return preferences.edit()
            .putString(INSTANCE_ORIGIN, origin)
            .putBoolean(ALLOW_INSECURE_HTTP, allowInsecureHttp)
            .commit();
    }

    private boolean isCredentialContextCurrent(long contextVersion, String instanceOrigin) {
        return credentialContextVersion.isCurrent(contextVersion) &&
            instanceOrigin != null &&
            instanceOrigin.equals(preferences.getString(INSTANCE_ORIGIN, null));
    }

    private static AuthorizationServiceConfiguration serviceConfiguration(String origin) {
        return new AuthorizationServiceConfiguration(
            Uri.parse(origin + "/connect/authorize"),
            Uri.parse(origin + "/connect/token"),
            null,
            Uri.parse(origin + "/connect/revoke"));
    }

    private boolean isDebuggable() {
        return (getContext().getApplicationInfo().flags & ApplicationInfo.FLAG_DEBUGGABLE) != 0;
    }

    static String normalizeInstanceOrigin(String candidate, boolean isDebuggable) {
        return normalizeInstanceOrigin(candidate, isDebuggable, false);
    }

    static String normalizeInstanceOrigin(
        String candidate,
        boolean isDebuggable,
        boolean allowInsecureHttp) {
        if (candidate == null) {
            throw new IllegalArgumentException("missing");
        }
        try {
            URI uri = URI.create(candidate.trim());
            String scheme = uri.getScheme();
            String host = uri.getHost();
            boolean debugLoopback = isDebuggable && "http".equalsIgnoreCase(scheme) &&
                ("127.0.0.1".equals(host) || "localhost".equalsIgnoreCase(host));
            boolean explicitPrivateLan = allowInsecureHttp &&
                "http".equalsIgnoreCase(scheme) &&
                NativeAuthConnectionBuilder.isPrivateIpv4(host);
            if (!("https".equalsIgnoreCase(scheme) || debugLoopback || explicitPrivateLan) ||
                host == null ||
                uri.getUserInfo() != null || uri.getQuery() != null || uri.getFragment() != null ||
                (uri.getPath() != null && !uri.getPath().isEmpty() && !"/".equals(uri.getPath()))) {
                throw new IllegalArgumentException("invalid");
            }
            int port = uri.getPort();
            String normalizedHost = host.contains(":") ? "[" + host + "]" : host.toLowerCase();
            return scheme.toLowerCase() + "://" + normalizedHost + (port == -1 ? "" : ":" + port);
        } catch (RuntimeException exception) {
            throw new IllegalArgumentException("invalid", exception);
        }
    }

    private static boolean isReady(String origin) {
        HttpURLConnection connection = null;
        try {
            connection = (HttpURLConnection) new URL(origin + "/health/ready").openConnection();
            connection.setRequestMethod("GET");
            connection.setConnectTimeout(5_000);
            connection.setReadTimeout(5_000);
            connection.setInstanceFollowRedirects(false);
            return connection.getResponseCode() == HttpURLConnection.HTTP_OK;
        } catch (Exception exception) {
            return false;
        } finally {
            if (connection != null) {
                connection.disconnect();
            }
        }
    }

    private static void revokeBestEffort(String origin, String refreshToken) {
        HttpURLConnection connection = null;
        try {
            byte[] body = ("token=" + Uri.encode(refreshToken) +
                "&token_type_hint=refresh_token&client_id=" + CLIENT_ID)
                .getBytes(StandardCharsets.UTF_8);
            connection = (HttpURLConnection) new URL(origin + "/connect/revoke").openConnection();
            connection.setRequestMethod("POST");
            connection.setConnectTimeout(5_000);
            connection.setReadTimeout(5_000);
            connection.setInstanceFollowRedirects(false);
            connection.setDoOutput(true);
            connection.setRequestProperty("Content-Type", "application/x-www-form-urlencoded");
            connection.getOutputStream().write(body);
            connection.getResponseCode();
        } catch (Exception ignored) {
            // The local credential is already gone; server-side expiry/reuse detection remains active.
        } finally {
            if (connection != null) {
                connection.disconnect();
            }
        }
    }
}
