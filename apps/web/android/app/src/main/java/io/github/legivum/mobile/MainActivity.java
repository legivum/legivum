package io.github.legivum.mobile;

import android.os.Bundle;
import android.webkit.WebView;

import androidx.activity.OnBackPressedCallback;

import com.getcapacitor.BridgeActivity;

public class MainActivity extends BridgeActivity {
    // Asks the page first (see apps/web/src/shared/platform/nativeBackButton.ts):
    // true when an open menu or dialog consumed the press.
    private static final String ASK_PAGE =
        "(function(){return !window.dispatchEvent("
            + "new CustomEvent('legivum:back',{cancelable:true}));})()";

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        registerPlugin(NativeAuthPlugin.class);
        registerPlugin(FileSavePlugin.class);
        registerPlugin(LocalStoragePlugin.class);
        registerPlugin(BackupFilePlugin.class);
        super.onCreate(savedInstanceState);
        getOnBackPressedDispatcher().addCallback(this, new OnBackPressedCallback(true) {
            @Override
            public void handleOnBackPressed() {
                WebView webView = getBridge() == null ? null : getBridge().getWebView();
                if (webView == null) {
                    leave(this);
                    return;
                }
                webView.evaluateJavascript(ASK_PAGE, handled -> {
                    if ("true".equals(handled)) {
                        return;
                    }
                    if (webView.canGoBack()) {
                        webView.goBack();
                    } else {
                        leave(this);
                    }
                });
            }
        });
    }

    // On the first screen, Android's own back behaviour applies.
    private void leave(OnBackPressedCallback callback) {
        callback.setEnabled(false);
        getOnBackPressedDispatcher().onBackPressed();
        callback.setEnabled(true);
    }
}
