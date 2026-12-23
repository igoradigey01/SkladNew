namespace SkladDB.Models;

public class Ревизия : AuditableEntity
{
    public string Code { get; set; } = null!;
    public int Type { get; set; }
    public DateTime DateStart { get; set; }
    public DateTime DateEnd { get; set; }
    public int Status { get; set; }
    public int СкладId { get; set; }
    public Guid UETR { get; set; }
    public string? Comment { get; set; }
    public DateTime DateCreated { get; set; }

    public Склад? Склад { get; set; }
    public ICollection<Расхождение> Расхождения { get; set; } = [];
}
