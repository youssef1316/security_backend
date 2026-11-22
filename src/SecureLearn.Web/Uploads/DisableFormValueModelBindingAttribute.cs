using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace SecureLearn.Web.Uploads;

/// <summary>
/// Stops MVC from reading the multipart body before the action runs. MVC's form value providers read (and buffer, partly to
/// a temp file) the WHOLE request body as soon as the content type is a form, even when the action binds nothing from it.
/// An upload action that streams the body itself (<see cref="MultipartUploadReader"/>) must switch them off, otherwise it
/// finds an empty stream. This is the pattern from the ASP.NET Core large-file-upload guidance.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class DisableFormValueModelBindingAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var factories = context.ValueProviderFactories;
        factories.RemoveType<FormValueProviderFactory>();
        factories.RemoveType<FormFileValueProviderFactory>();
        factories.RemoveType<JQueryFormValueProviderFactory>();
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
