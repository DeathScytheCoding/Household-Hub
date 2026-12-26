// The save button that settings forms share: it confirms a save and is grey while there is nothing to save.

/// <summary>
/// Builds the end of a settings form. The form itself needs the <c>data-settings</c> attribute, which is what
/// <see cref="Script"/> looks for. Without JavaScript the button simply stays available.
/// </summary>
public static class SettingsForms
{
    private const string SavedField = "saved";

    /// <summary>Added to every signed-in page. It greys out the save button until a value differs from the saved one.</summary>
    public const string Script = """
        (function(){
          document.querySelectorAll('form[data-settings]').forEach(function(form){
            const button=form.querySelector('.save-row button'),note=form.querySelector('.save-row [role=status]');
            const differs=function(field){
              if(field.type==='checkbox')return field.checked!==field.defaultChecked;
              return field.type!=='hidden'&&'defaultValue' in field&&field.value!==field.defaultValue;
            };
            const update=function(){
              button.disabled=!Array.from(form.elements).some(differs);
              if(!button.disabled)note.textContent='';
            };
            form.addEventListener('input',update);
            // Browsers put typed values back when a page is reopened, which can be after this script has run.
            window.addEventListener('pageshow',update);
            update();
          });
          const address=new URL(location.href);
          // Reloading the page later must not claim that something was saved just now.
          if(address.searchParams.has('saved')){address.searchParams.delete('saved');history.replaceState(null,'',address);}
        })();
        """;

    /// <summary>The address to go to after saving, so that the page can confirm it.</summary>
    /// <param name="page">The page with the form, without a query.</param>
    /// <param name="form">The form's name, which is also the id of the section to scroll to.</param>
    /// <returns>The address of the page, marked as saved.</returns>
    public static string SavedAddress(string page, string form) => $"{page}?{SavedField}={form}#{form}";

    /// <summary>Whether the page was opened by saving this form.</summary>
    /// <param name="context">The current request.</param>
    /// <param name="form">The form's name.</param>
    /// <returns>True right after the form was saved.</returns>
    public static bool WasSaved(HttpContext context, string form) => context.Request.Query[SavedField] == form;

    /// <summary>The save button and its confirmation.</summary>
    /// <param name="label">The button's text, as HTML.</param>
    /// <param name="saved">Whether the form was just saved.</param>
    /// <returns>The end of the form as HTML.</returns>
    public static string SaveRow(string label, bool saved) =>
        $"<div class='save-row'><button>{label}</button><span role='status'>{(saved ? "Saved" : "")}</span></div>";
}
