namespace PostBridge.Domain.Enums;

/// <summary>
/// The data type a ticket variable carries. The bridge deserialises the value
/// from the print request accordingly and the encoder/renderer expand it.
/// </summary>
public enum VariableType
{
    /// <summary>Plain text token — replaced as-is in every element that references {{Name}}.</summary>
    String = 0,

    /// <summary>Numeric value — culture-invariant; can be formatted with a pattern.</summary>
    Number = 1,

    /// <summary>
    /// An array of objects — each object's properties map to columns defined by
    /// <see cref="Entities.TicketVariable.ArrayColumns"/>. The encoder expands it
    /// into multiple rows when the ticket contains an ArrayTable element bound
    /// to this variable.
    /// </summary>
    Array = 2,

    /// <summary>
    /// A dynamic image sent as a Base64 data-URI or a URL. The bridge resolves it
    /// to a local temp file so the encoder can rasterise it.
    /// </summary>
    Image = 3,
}
