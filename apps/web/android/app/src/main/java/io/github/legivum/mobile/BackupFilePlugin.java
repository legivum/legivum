package io.github.legivum.mobile;

import android.app.Activity;
import android.content.Intent;
import android.net.Uri;
import android.util.Base64;

import androidx.activity.result.ActivityResult;

import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.ActivityCallback;
import com.getcapacitor.annotation.CapacitorPlugin;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.io.RandomAccessFile;

/**
 * The one file a backup is written to or read from, in pieces, because all
 * photos together may not fit in memory. What is inside is the page's business.
 * FileSavePlugin takes the finished file to the place the reader chooses.
 */
@CapacitorPlugin(name = "BackupFile")
public class BackupFilePlugin extends Plugin {
    private static final int MAXIMUM_PART = 64 * 1024 * 1024;

    static File file(android.content.Context context) {
        return new File(context.getCacheDir(), "backup.zip");
    }

    @PluginMethod
    public void begin(PluginCall call) {
        write(call, new byte[0], false);
    }

    @PluginMethod
    public void append(PluginCall call) {
        String base64 = call.getString("base64");
        if (base64 == null) {
            call.reject("The part is missing.", "INVALID_PART");
            return;
        }
        try {
            write(call, Base64.decode(base64, Base64.DEFAULT), true);
        } catch (IllegalArgumentException exception) {
            call.reject("The part is damaged.", "INVALID_PART");
        }
    }

    private void write(PluginCall call, byte[] part, boolean append) {
        try (FileOutputStream out = new FileOutputStream(file(getContext()), append)) {
            out.write(part);
        } catch (IOException exception) {
            call.reject("The file could not be written.", "WRITE_FAILED");
            return;
        }
        call.resolve();
    }

    @PluginMethod
    public void size(PluginCall call) {
        call.resolve(new JSObject().put("size", file(getContext()).length()));
    }

    @PluginMethod
    public void read(PluginCall call) {
        // As a long: a full shelf of photos can pass what an int can count.
        long offset = call.getData().optLong("offset", -1);
        Integer length = call.getInt("length");
        if (offset < 0 || length == null || length < 0 || length > MAXIMUM_PART) {
            call.reject("The part is not in the file.", "INVALID_PART");
            return;
        }
        byte[] part = new byte[length];
        try (RandomAccessFile in = new RandomAccessFile(file(getContext()), "r")) {
            in.seek(offset);
            in.readFully(part);
        } catch (IOException exception) {
            call.reject("The file could not be read.", "READ_FAILED");
            return;
        }
        call.resolve(new JSObject().put("base64", Base64.encodeToString(part, Base64.NO_WRAP)));
    }

    /** Lets the reader choose a file and keeps a copy of it to look at. */
    @PluginMethod
    public void pick(PluginCall call) {
        // Any kind: other apps do not agree on what a ZIP file is called.
        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT)
            .addCategory(Intent.CATEGORY_OPENABLE)
            .setType("*/*");
        startActivityForResult(call, intent, "handleChoice");
    }

    @ActivityCallback
    private void handleChoice(PluginCall call, ActivityResult result) {
        if (call == null) {
            return;
        }
        Uri place = result.getData() == null ? null : result.getData().getData();
        if (result.getResultCode() != Activity.RESULT_OK || place == null) {
            call.resolve(new JSObject().put("picked", false));
            return;
        }
        getBridge().execute(() -> {
            try (InputStream in = getContext().getContentResolver().openInputStream(place);
                 OutputStream out = new FileOutputStream(file(getContext()))) {
                if (in == null) {
                    throw new IOException("The file could not be opened.");
                }
                copy(in, out);
            } catch (IOException | SecurityException exception) {
                call.reject("The file could not be read.", "READ_FAILED");
                return;
            }
            call.resolve(new JSObject().put("picked", true));
        });
    }

    @PluginMethod
    public void discard(PluginCall call) {
        file(getContext()).delete();
        call.resolve();
    }

    static void copy(InputStream in, OutputStream out) throws IOException {
        byte[] part = new byte[65_536];
        for (int count = in.read(part); count >= 0; count = in.read(part)) {
            out.write(part, 0, count);
        }
    }
}
