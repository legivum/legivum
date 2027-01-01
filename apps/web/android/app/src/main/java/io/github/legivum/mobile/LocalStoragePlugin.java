package io.github.legivum.mobile;

import android.content.ContentValues;
import android.content.Context;
import android.database.Cursor;
import android.database.sqlite.SQLiteDatabase;
import android.database.sqlite.SQLiteOpenHelper;
import android.util.Base64;

import com.getcapacitor.JSArray;
import com.getcapacitor.JSObject;
import com.getcapacitor.Plugin;
import com.getcapacitor.PluginCall;
import com.getcapacitor.PluginMethod;
import com.getcapacitor.annotation.CapacitorPlugin;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.util.HashMap;
import java.util.Map;
import java.util.regex.Pattern;

/**
 * Keeps the books of somebody without a server. The web view's own storage may
 * be cleared when the phone runs out of room; this folder is only removed with
 * the app.
 */
@CapacitorPlugin(name = "LocalStorage")
public class LocalStoragePlugin extends Plugin {
    private static final Pattern NAME = Pattern.compile("[0-9a-f-]{36}");

    // The phone's own books, and what an account on a server left here. Each has
    // a file of its own, so that no account can meet the records of another.
    private static final String OWN = "legivum.db";
    private static final Pattern ACCOUNT = Pattern.compile("[0-9a-f]{64}");

    private final Map<String, SQLiteDatabase> databases = new HashMap<>();

    private synchronized SQLiteDatabase database(PluginCall call) {
        String account = call.getString("account");
        if (account != null && !ACCOUNT.matcher(account).matches()) {
            throw new IllegalArgumentException("The account is not valid.");
        }
        String file = account == null ? OWN : "account-" + account + ".db";
        SQLiteDatabase open = databases.get(file);
        if (open == null) {
            open = new Records(getContext(), file).getWritableDatabase();
            databases.put(file, open);
        }
        return open;
    }

    @PluginMethod
    public void load(PluginCall call) {
        JSArray records = new JSArray();
        try (Cursor row = database(call).rawQuery("SELECT collection, id, body FROM records", null)) {
            while (row.moveToNext()) {
                records.put(new JSObject()
                    .put("collection", row.getString(0))
                    .put("id", row.getString(1))
                    .put("body", row.getString(2)));
            }
        } catch (RuntimeException exception) {
            call.reject("The books could not be opened.", "STORAGE_FAILED");
            return;
        }
        call.resolve(new JSObject().put("records", records));
    }

    @PluginMethod
    public void commit(PluginCall call) {
        JSArray changes = call.getArray("changes");
        if (changes == null) {
            call.reject("There is nothing to keep.", "INVALID_CHANGE");
            return;
        }
        try {
            SQLiteDatabase open = database(call);
            open.beginTransaction();
            try {
                // A restored backup takes the place of everything at once.
                if (Boolean.TRUE.equals(call.getBoolean("clear", false))) {
                    open.delete("records", null, null);
                }
                for (int index = 0; index < changes.length(); index++) {
                    apply(open, changes.getJSONObject(index));
                }
                open.setTransactionSuccessful();
            } finally {
                open.endTransaction();
            }
        } catch (JSONException | RuntimeException exception) {
            call.reject("The change could not be kept.", "STORAGE_FAILED");
            return;
        }
        call.resolve();
    }

    private static void apply(SQLiteDatabase open, JSONObject change) throws JSONException {
        String collection = change.getString("collection");
        String id = change.getString("id");
        if (change.isNull("body")) {
            open.delete("records", "collection = ? AND id = ?", new String[] { collection, id });
            return;
        }
        ContentValues values = new ContentValues();
        values.put("collection", collection);
        values.put("id", id);
        values.put("body", change.getString("body"));
        open.insertWithOnConflict("records", null, values, SQLiteDatabase.CONFLICT_REPLACE);
    }

    @PluginMethod
    public void writePicture(PluginCall call) {
        File picture = picture(call);
        String base64 = call.getString("base64");
        if (picture == null || base64 == null) {
            call.reject("The picture is incomplete.", "INVALID_PICTURE");
            return;
        }
        // Whole or not at all: the phone may go out in the middle.
        File unfinished = new File(picture.getPath() + ".part");
        try {
            try (FileOutputStream out = new FileOutputStream(unfinished)) {
                out.write(Base64.decode(base64, Base64.DEFAULT));
                out.getFD().sync();
            }
            if (!unfinished.renameTo(picture)) throw new IOException("rename");
        } catch (IOException | IllegalArgumentException exception) {
            unfinished.delete();
            call.reject("The picture could not be kept.", "STORAGE_FAILED");
            return;
        }
        call.resolve();
    }

    @PluginMethod
    public void readPicture(PluginCall call) {
        File picture = picture(call);
        if (picture == null || !picture.isFile()) {
            call.resolve(new JSObject());
            return;
        }
        try (InputStream in = new FileInputStream(picture)) {
            ByteArrayOutputStream bytes = new ByteArrayOutputStream((int) picture.length());
            byte[] part = new byte[16_384];
            for (int count = in.read(part); count >= 0; count = in.read(part)) {
                bytes.write(part, 0, count);
            }
            call.resolve(new JSObject()
                .put("base64", Base64.encodeToString(bytes.toByteArray(), Base64.NO_WRAP)));
        } catch (IOException exception) {
            call.reject("The picture could not be read.", "STORAGE_FAILED");
        }
    }

    @PluginMethod
    public void deletePicture(PluginCall call) {
        File picture = picture(call);
        if (picture != null) picture.delete();
        call.resolve();
    }

    private File picture(PluginCall call) {
        String name = call.getString("name");
        if (name == null || !NAME.matcher(name).matches()) return null;
        File folder = new File(getContext().getFilesDir(), "pictures");
        return folder.isDirectory() || folder.mkdirs() ? new File(folder, name + ".jpg") : null;
    }

    private static final class Records extends SQLiteOpenHelper {
        Records(Context context, String file) {
            super(context, file, null, 1);
        }

        @Override
        public void onCreate(SQLiteDatabase created) {
            created.execSQL("CREATE TABLE records (collection TEXT NOT NULL, id TEXT NOT NULL,"
                + " body TEXT NOT NULL, PRIMARY KEY (collection, id)) WITHOUT ROWID");
        }

        @Override
        public void onUpgrade(SQLiteDatabase opened, int from, int to) {
            throw new IllegalStateException("There is only one version yet.");
        }
    }
}
