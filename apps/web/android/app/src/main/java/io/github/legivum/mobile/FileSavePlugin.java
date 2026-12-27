package io.github.legivum.mobile;

import android.app.Activity;
import android.content.Intent;
import android.net.Uri;

import androidx.activity.result.ActivityResult;

import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.ActivityCallback;
import com.getcapacitor.annotation.CapacitorPlugin;

import java.io.IOException;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;

/**
 * Saves a text file where the reader chooses. Android's own file picker grants
 * access to that one file, so the app needs no storage permission.
 */
@CapacitorPlugin(name = "FileSave")
public class FileSavePlugin extends Plugin {
    @PluginMethod
    public void save(PluginCall call) {
        String name = call.getString("name");
        String mimeType = call.getString("mimeType");
        if (name == null || name.isEmpty() || mimeType == null || call.getString("text") == null) {
            call.reject("The file is incomplete.", "INVALID_FILE");
            return;
        }
        Intent intent = new Intent(Intent.ACTION_CREATE_DOCUMENT)
            .addCategory(Intent.CATEGORY_OPENABLE)
            .setType(mimeType)
            .putExtra(Intent.EXTRA_TITLE, name);
        startActivityForResult(call, intent, "handlePlace");
    }

    @ActivityCallback
    private void handlePlace(PluginCall call, ActivityResult result) {
        if (call == null) {
            return;
        }
        Uri place = result.getData() == null ? null : result.getData().getData();
        if (result.getResultCode() != Activity.RESULT_OK || place == null) {
            call.resolve(answer(false));
            return;
        }
        String text = call.getString("text");
        if (text == null) {
            // Android ended the app while its file picker was open.
            call.reject("The file is gone.", "FILE_LOST");
            return;
        }
        getBridge().execute(() -> {
            // "wt" also shortens an older file that is replaced.
            try (OutputStream file = getContext().getContentResolver().openOutputStream(place, "wt")) {
                if (file == null) {
                    throw new IOException("The file could not be opened.");
                }
                file.write(text.getBytes(StandardCharsets.UTF_8));
            } catch (IOException | SecurityException exception) {
                call.reject("The file could not be written.", "WRITE_FAILED");
                return;
            }
            call.resolve(answer(true));
        });
    }

    private static JSObject answer(boolean saved) {
        JSObject result = new JSObject();
        result.put("saved", saved);
        return result;
    }
}
