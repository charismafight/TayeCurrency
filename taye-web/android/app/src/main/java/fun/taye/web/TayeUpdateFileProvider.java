package fun.taye.web;

import androidx.core.content.FileProvider;

/** Narrow provider for update APK reads only; never share application files or sessions. */
public final class TayeUpdateFileProvider extends FileProvider {}
