using System.ComponentModel.DataAnnotations;

namespace UserManagementAPI;

public class User
{
    public int Id { get; set; }

    [Required, StringLength(100, MinimumLength = 1)]
    public required string FirstName { get; set; }

    [Required, StringLength(100, MinimumLength = 1)]
    public required string LastName { get; set; }

    [Required, EmailAddress, StringLength(256)]
    public required string Email { get; set; }

    [StringLength(100)]
    public string? Department { get; set; }

    [StringLength(100)]
    public string? JobTitle { get; set; }
}
