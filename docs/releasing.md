# Release Legivum

For maintainers. A release is an image for Intel/AMD and ARM computers, the
self-hosting bundle with its installer, and the signed Android app.

## Once: the Android key

```bash
scripts/release/android-key.sh
```

Run it on your own computer. It makes the key in `~/legivum-release-key` and
gives it to the `release` environment on GitHub. Copy the folder somewhere safe.
Phones accept an update only when it is signed with the same key, so a lost key
means that everybody has to remove the app and install it again.

In the repository settings, limit the `release` environment to tags that start
with `v`, and ask for a review if there is more than one maintainer.

## Each time

1. Merge everything that belongs to the release and check that `main` is green.
2. Tag it. Try a release candidate first when installation or the database
   changed:

   ```bash
   git fetch origin
   git tag v0.1.0-rc.1 origin/main
   git push origin v0.1.0-rc.1
   ```

3. The `release` workflow builds both images, installs each one from a fresh
   bundle, saves and restores it, signs the app, and prepares a **draft**.
4. Read the draft on the releases page, write what is new for readers, try the
   app on a phone, and publish it.

Nobody can see the draft, and `./legivum update` does not find it, until it is
published. A release candidate is marked as a pre-release and is never what
`update` moves to by itself.

The first time, make the package `ghcr.io/legivum/legivum` public in the
organisation's package settings. Otherwise only members can download it.

## Versions

`MAJOR.MINOR.PATCH`. The database only moves forward: going back to an older
version means restoring the backup that `./legivum update` made.

The workflow has write access and sees the signing key. Its exact content is
held by `scripts/deployment/release-workflow.mjs`, which the security gate
checks, so a change has to be made in both places.
