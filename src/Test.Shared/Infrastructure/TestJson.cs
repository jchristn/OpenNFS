namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics.CodeAnalysis;
    using System.IO;
    using System.Reflection;
    using System.Text;
    using System.Text.Json;

    /// <summary>
    /// Writes flat JSON objects (for example sample-server configuration files) from anonymous or
    /// plain objects without reflection-based <see cref="JsonSerializer"/>, so the shared suites
    /// run unchanged under trimming and native AOT. The generic parameter carries the
    /// <see cref="DynamicallyAccessedMembersAttribute"/> that keeps the public properties of each
    /// anonymous type a caller passes.
    /// </summary>
    internal static class TestJson
    {
        internal static string SerializeObject<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
            T value,
            bool indented = false)
            where T : notnull
        {
            ArgumentNullException.ThrowIfNull(value);

            using MemoryStream buffer = new MemoryStream();
            using (Utf8JsonWriter writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = indented }))
            {
                writer.WriteStartObject();
                foreach (PropertyInfo property in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    writer.WritePropertyName(property.Name);
                    WriteValue(writer, property.Name, property.GetValue(value));
                }

                writer.WriteEndObject();
            }

            return Encoding.UTF8.GetString(buffer.ToArray());
        }

        internal static string JoinArray(IReadOnlyList<string> serializedObjects)
        {
            ArgumentNullException.ThrowIfNull(serializedObjects);
            return "[" + string.Join(",", serializedObjects) + "]";
        }

        private static void WriteValue(Utf8JsonWriter writer, string propertyName, object? value)
        {
            switch (value)
            {
                case null:
                    writer.WriteNullValue();
                    break;
                case string text:
                    writer.WriteStringValue(text);
                    break;
                case bool flag:
                    writer.WriteBooleanValue(flag);
                    break;
                case int number:
                    writer.WriteNumberValue(number);
                    break;
                case uint number:
                    writer.WriteNumberValue(number);
                    break;
                case long number:
                    writer.WriteNumberValue(number);
                    break;
                case ulong number:
                    writer.WriteNumberValue(number);
                    break;
                case double number:
                    writer.WriteNumberValue(number);
                    break;
                case IEnumerable<string> texts:
                    writer.WriteStartArray();
                    foreach (string item in texts)
                    {
                        writer.WriteStringValue(item);
                    }

                    writer.WriteEndArray();
                    break;
                default:
                    throw new NotSupportedException(
                        "TestJson cannot write property '" + propertyName + "' of type '"
                        + value.GetType().FullName + "'. Supported values are null, string, bool, integer and double numbers, and string sequences.");
            }
        }
    }
}
