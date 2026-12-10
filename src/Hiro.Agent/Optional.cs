using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hiro.Agent;

/// <summary>
/// A request field that is either left out of the body or sent with a value, <c>null</c> included.
/// </summary>
/// <remarks>
/// Left unset (the default) the field is not sent, so the service keeps what it has. Assigned,
/// even to <c>null</c>, it is sent: <c>settings.WebTools = null</c> clears the stored value, while
/// leaving <c>WebTools</c> alone changes nothing. Assign a plain value directly, as in
/// <c>patch.ShowReasoning = true</c>.
/// </remarks>
/// <typeparam name="T">The field's type, nullable when the service accepts <c>null</c>.</typeparam>
[JsonConverter(typeof(OptionalJsonConverterFactory))]
public readonly struct Optional<T> : IEquatable<Optional<T>>
{
    private readonly T _value;

    /// <summary>A field that is sent with <paramref name="value"/>.</summary>
    public Optional(T value)
    {
        _value = value;
        HasValue = true;
    }

    /// <summary>Whether the field is sent.</summary>
    public bool HasValue { get; }

    /// <summary>The value sent; throws when the field is left out.</summary>
    public T Value => HasValue
        ? _value
        : throw new InvalidOperationException("This optional field is not set.");

    /// <summary>A field left out of the body.</summary>
    public static Optional<T> Unset => default;

    /// <summary>Send <paramref name="value"/>.</summary>
    public static implicit operator Optional<T>(T value) => new(value);

    /// <inheritdoc />
    public bool Equals(Optional<T> other) =>
        HasValue == other.HasValue && EqualityComparer<T>.Default.Equals(_value, other._value);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Optional<T> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HasValue ? HashCode.Combine(true, _value) : 0;

    /// <summary>The value, <c>null</c>, or <c>Unset</c>.</summary>
    public override string ToString() => HasValue ? _value?.ToString() ?? "null" : "Unset";

    /// <summary>Equal when both are unset, or both are set to equal values.</summary>
    public static bool operator ==(Optional<T> left, Optional<T> right) => left.Equals(right);

    /// <summary>The opposite of <c>==</c>.</summary>
    public static bool operator !=(Optional<T> left, Optional<T> right) => !left.Equals(right);
}

/// <summary>Reads and writes <see cref="Optional{T}"/> as its value.</summary>
internal sealed class OptionalJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(Optional<>);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var inner = typeToConvert.GetGenericArguments()[0];
        return (JsonConverter)Activator.CreateInstance(typeof(OptionalJsonConverter<>).MakeGenericType(inner))!;
    }

    private sealed class OptionalJsonConverter<T> : JsonConverter<Optional<T>>
    {
        public override bool HandleNull => true;

        public override Optional<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(JsonSerializer.Deserialize<T>(ref reader, options)!);

        public override void Write(Utf8JsonWriter writer, Optional<T> value, JsonSerializerOptions options)
        {
            if (!value.HasValue)
            {
                // Only reached when a caller serializes the struct itself: properties that hold an
                // unset Optional are skipped by JsonIgnoreCondition.WhenWritingDefault.
                writer.WriteNullValue();
                return;
            }

            JsonSerializer.Serialize(writer, value.Value, options);
        }
    }
}
