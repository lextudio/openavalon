package org.librewpf;

import android.webkit.JavascriptInterface;
import android.webkit.ValueCallback;

/**
 * The object of the pages in a WebView through which their scripts reach LibreWPF.Sdk.WebView.Android.cs. A script that calls it waits for the
 * answer, and the call comes on a thread of the WebView, also while the main thread waits for the script.
 */
public final class ScriptBridge {
    private final ValueCallback<String[]> callback;

    public ScriptBridge(ValueCallback<String[]> callback) {
        this.callback = callback;
    }

    @JavascriptInterface
    public String call(String message) {
        String[] messageAndAnswer = { message, null };
        callback.onReceiveValue(messageAndAnswer);
        return messageAndAnswer[1];
    }
}
