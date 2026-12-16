using System.ComponentModel.DataAnnotations;

namespace FastBite.Models;

public class ProfileInput
{
    [Required,StringLength(100)] public string Name {get;set;}="";
    [Required,Phone,StringLength(30)] public string PhoneNumber {get;set;}="";
    [Required,StringLength(300)] public string Address {get;set;}="";
}

public class EmailInput
{
    [Required,EmailAddress] public string Email {get;set;}="";
}

public class NewPasswordInput
{
    [Required,MinLength(8),DataType(DataType.Password)] public string NewPassword {get;set;}="";
    [Required,Compare(nameof(NewPassword)),DataType(DataType.Password)] public string ConfirmPassword {get;set;}="";
}

public class ChangePasswordInput : NewPasswordInput
{
    [Required,DataType(DataType.Password)] public string CurrentPassword {get;set;}="";
}

public class ResetPasswordInput : NewPasswordInput
{
    [EmailAddress] public string? Email {get;set;}
    [Required] public string UserId {get;set;}="";
    [Required] public string Code {get;set;}="";
}

public class ChangeEmailInput : EmailInput
{
    [Required,DataType(DataType.Password)] public string CurrentPassword {get;set;}="";
}

public class ExternalRegisterInput : ProfileInput
{
    [Required,EmailAddress] public string Email {get;set;}="";
}
