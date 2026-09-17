package io.github.legivum.mobile;

final class CredentialContextVersion {
    private long value;

    long snapshot() {
        return value;
    }

    boolean isCurrent(long candidate) {
        return candidate == value;
    }

    void invalidate() {
        value++;
    }
}
