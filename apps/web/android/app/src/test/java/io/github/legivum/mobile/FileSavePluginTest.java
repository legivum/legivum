package io.github.legivum.mobile;

import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

import org.junit.Test;

public class FileSavePluginTest {
    @Test
    public void acceptsTitlesAsFileNames() {
        assertTrue(FileSavePlugin.isPlainName("İnce Memed.jpg"));
    }

    @Test
    public void keepsSharedFilesInTheirFolder() {
        for (String name : new String[] {null, "", "..", "../token", "a/b.jpg", "a\\b.jpg", "a\0b"}) {
            assertFalse(FileSavePlugin.isPlainName(name));
        }
    }
}
