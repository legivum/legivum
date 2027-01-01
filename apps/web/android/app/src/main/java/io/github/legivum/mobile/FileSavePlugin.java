package io.github.legivum.mobile;

import android.app.Activity;
import android.content.ClipData;
import android.content.Intent;
import android.net.Uri;
import android.util.Base64;

import androidx.activity.result.ActivityResult;
import androidx.core.content.FileProvider;

import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.ActivityCallback;
import com.getcapacitor.annotation.CapacitorPlugin;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;

/**
 * Saves a file where the reader chooses, or hands it to an app they choose.
 * Android's own windows grant access to that one file, so the app needs no
 * storage permission.
 */
@CapacitorPlugin(name = "FileSave")
public class FileSavePlugin extends Plugin {
    // Below the cache folder, which the FileProvider in the manifest covers.
    private static final String SHARED_FOLDER = "shared";

    // What waits for a place. It must not stay in the call: Capacitor keeps the
    // call in the saved state of the app, and Android ends an app whose state is
    // larger than about half a megabyte.
    private byte[] waiting;

    @PluginMethod
    public void save(PluginCall call) {
        String name = call.getString("name");
        String mimeType = call.getString("mimeType");
        // The finished backup is a file already, and may be too large for memory.
        boolean isBackup = Boolean.TRUE.equals(call.getBoolean("backup", false));
        byte[] content = isBackup ? null : content(call);
        if (name == null || name.isEmpty() || mimeType == null
            || (isBackup ? !BackupFilePlugin.file(getContext()).isFile() : content == null)) {
            call.reject("The file is incomplete.", "INVALID_FILE");
            return;
        }
        waiting = content;
        call.getData().remove("text");
        call.getData().remove("base64");
        Intent intent = new Intent(Intent.ACTION_CREATE_DOCUMENT)
            .addCategory(Intent.CATEGORY_OPENABLE)
            .setType(mimeType)
            .putExtra(Intent.EXTRA_TITLE, name);
        startActivityForResult(call, intent, "handlePlace");
    }

    @ActivityCallback
    private void handlePlace(PluginCall call, ActivityResult result) {
        byte[] content = waiting;
        waiting = null;
        if (call == null) {
            return;
        }
        Uri place = result.getData() == null ? null : result.getData().getData();
        if (result.getResultCode() != Activity.RESULT_OK || place == null) {
            call.resolve(answer(false));
            return;
        }
        boolean isBackup = Boolean.TRUE.equals(call.getBoolean("backup", false));
        if (isBackup ? !BackupFilePlugin.file(getContext()).isFile() : content == null) {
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
                if (isBackup) {
                    try (FileInputStream backup = new FileInputStream(BackupFilePlugin.file(getContext()))) {
                        BackupFilePlugin.copy(backup, file);
                    }
                } else {
                    file.write(content);
                }
            } catch (IOException | SecurityException exception) {
                call.reject("The file could not be written.", "WRITE_FAILED");
                return;
            }
            call.resolve(answer(true));
        });
    }

    /** Opens Android's share window. Which app is chosen there stays unknown. */
    @PluginMethod
    public void share(PluginCall call) {
        String name = call.getString("name");
        String mimeType = call.getString("mimeType");
        byte[] content = content(call);
        if (!isPlainName(name) || mimeType == null || content == null) {
            call.reject("The file is incomplete.", "INVALID_FILE");
            return;
        }
        getBridge().execute(() -> {
            Uri place;
            try {
                place = keepForSharing(name, content);
            } catch (IOException | IllegalArgumentException exception) {
                call.reject("The file could not be written.", "WRITE_FAILED");
                return;
            }
            Intent send = new Intent(Intent.ACTION_SEND)
                .setType(mimeType)
                .putExtra(Intent.EXTRA_STREAM, place)
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
            // The share window shows its preview from here.
            send.setClipData(ClipData.newRawUri(null, place));
            getBridge().executeOnMainThread(() -> {
                getActivity().startActivity(Intent.createChooser(send, null));
                call.resolve();
            });
        });
    }

    private Uri keepForSharing(String name, byte[] content) throws IOException {
        File folder = new File(getContext().getCacheDir(), SHARED_FOLDER);
        if (!folder.isDirectory() && !folder.mkdirs()) {
            throw new IOException("The folder could not be made.");
        }
        // The other app reads the file later, so it stays until the next one.
        File[] earlier = folder.listFiles();
        if (earlier != null) {
            for (File file : earlier) {
                if (!file.delete()) {
                    throw new IOException("An earlier file could not be removed.");
                }
            }
        }
        File file = new File(folder, name);
        try (FileOutputStream stream = new FileOutputStream(file)) {
            stream.write(content);
        }
        return FileProvider.getUriForFile(
            getContext(), getContext().getPackageName() + ".fileprovider", file);
    }

    static boolean isPlainName(String name) {
        return name != null
            && !name.isEmpty()
            && !name.startsWith(".")
            && name.indexOf('/') < 0
            && name.indexOf('\\') < 0
            && name.indexOf('\0') < 0;
    }

    /** What the page sent, as text or as Base64; null when neither is there. */
    private static byte[] content(PluginCall call) {
        String text = call.getString("text");
        if (text != null) {
            return text.getBytes(StandardCharsets.UTF_8);
        }
        String base64 = call.getString("base64");
        try {
            return base64 == null ? null : Base64.decode(base64, Base64.DEFAULT);
        } catch (IllegalArgumentException exception) {
            return null;
        }
    }

    private static JSObject answer(boolean saved) {
        JSObject result = new JSObject();
        result.put("saved", saved);
        return result;
    }
}
