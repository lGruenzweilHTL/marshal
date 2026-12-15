namespace Marshal.Core.Configuration.Editing;

/// <summary>Stable error codes of <see cref="IYamlPatcher"/>.</summary>
public static class YamlPatchErrorCodes
{
    /// <summary>The path touches a construct the patcher does not edit (anchor, alias, tag, merge key, ...).</summary>
    public const string RawOnly = "config.raw_only";

    /// <summary>The text is not valid YAML.</summary>
    public const string InvalidYaml = "config.invalid_yaml";

    /// <summary>The path has bad syntax or does not fit the structure (key on a sequence, ...).</summary>
    public const string InvalidPath = "config.invalid_path";

    /// <summary>The path leads to nothing the operation can work on.</summary>
    public const string PathNotFound = "config.path_not_found";

    /// <summary>An <see cref="YamlAddOperation"/> names a key that already exists.</summary>
    public const string PathExists = "config.path_exists";

    /// <summary>The value has a type that cannot be written as YAML.</summary>
    public const string InvalidValue = "config.invalid_value";

    /// <summary>The patched text did not parse to the expected result; nothing is returned.</summary>
    public const string PatchFailed = "config.patch_failed";
}
