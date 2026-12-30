using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;

namespace DSCParser.PSDSC
{
    /// <summary>
    /// The content of a DscSchemaCache.json file, as written by Export-DscSchemaCache of
    /// M365DSC.PSDesiredStateConfiguration.
    /// </summary>
    public sealed class DscSchemaCacheFile
    {
        private const long SupportedFormatVersion = 2;

        private DscSchemaCacheFile(string moduleName, DscKeywordSet keywords)
        {
            ModuleName = moduleName;
            Keywords = keywords;
        }

        /// <summary>
        /// The name of the module the cache describes
        /// </summary>
        public string ModuleName { get; }

        /// <summary>
        /// The keywords of all resources and nested types of the module
        /// </summary>
        public DscKeywordSet Keywords { get; }

        /// <summary>
        /// Reads a cache file. Returns null and the reason when the file has another format version or does
        /// not match the module files next to it.
        /// </summary>
        /// <param name="path">The full path to the cache file in the folder of its module</param>
        /// <param name="skipReason">The reason why the file cannot be used, otherwise null</param>
        public static DscSchemaCacheFile? Read(string path, out string? skipReason)
        {
            // Line 1 is the header with the line number of every keyword, line 2 lists the source files.
            string[] lines = File.ReadAllLines(path);
            IDictionary header = ReadObject(lines, 0);
            if (header["formatVersion"] is not SupportedFormatVersion)
            {
                skipReason = $"The format version '{header["formatVersion"]}' is not supported.";
                return null;
            }

            string moduleFolder = Path.GetDirectoryName(path)!;
            foreach (DictionaryEntry source in ReadObject(lines, 1))
            {
                string relativePath = ((string)source.Key).Replace('\\', Path.DirectorySeparatorChar);
                FileInfo sourceFile = new(Path.Combine(moduleFolder, relativePath));
                if (!sourceFile.Exists || !sourceFile.Length.Equals(GetMap(source.Value, "source file")["length"]))
                {
                    skipReason = $"The module file '{source.Key}' is missing or was changed.";
                    return null;
                }
            }

            List<object> keywords = [];
            foreach (DictionaryEntry keyword in GetMap(header["index"], "index"))
            {
                keywords.Add(ReadObject(lines, Convert.ToInt32(keyword.Value)));
            }

            string moduleName = GetMap(header["module"], "module")["name"] as string
                ?? throw new InvalidDataException("The schema cache has no module name.");
            skipReason = null;
            return new DscSchemaCacheFile(moduleName, DscKeywordSet.FromSchemaCache(keywords));
        }

        private static IDictionary ReadObject(string[] lines, int index)
        {
            if (index < 0 || index >= lines.Length)
            {
                throw new InvalidDataException($"The schema cache has no line {index + 1}.");
            }

            return GetMap(JsonReader.Parse(lines[index]), $"line {index + 1}");
        }

        private static IDictionary GetMap(object? value, string name)
        {
            return value as IDictionary ?? throw new InvalidDataException($"The schema cache has no valid {name}.");
        }
    }
}
