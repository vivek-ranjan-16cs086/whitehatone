using System.ComponentModel.DataAnnotations;

namespace Whitehatone.Web.Models;

public class LoginModel
{
    [Required, EmailAddress, MaxLength(254)]
    public string Email { get; set; } = "";

    [Required, MaxLength(128), DataType(DataType.Password)]
    public string Password { get; set; } = "";
}
