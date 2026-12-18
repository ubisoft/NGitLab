using System.IO;

namespace NGitLab.Models;

public sealed class FormDataContent
{
    public FormDataContent(Stream stream, string name)
        : this(stream, name, "file")
    {
    }

    public FormDataContent(Stream stream, string name, string fieldName)
    {
        Stream = stream;
        Name = name;
        FieldName = fieldName;
    }

    // <summary>
    // The stream to be uploaded
    // </summary>
    public Stream Stream { get; }

    // <summary>
    // The name of the file being uploaded
    // </summary>
    public string Name { get; }

    // <summary>
    // The name of the multipart form field that carries the file ("file" unless the endpoint expects another one)
    // </summary>
    public string FieldName { get; }
}
