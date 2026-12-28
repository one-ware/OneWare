using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace OneWare.Essentials.LanguageService;

public class TypeAssistanceIconStore
{
    public static readonly TypeAssistanceIconStore Instance = new();

    private Dictionary<string, IImage?>? _customIcons;

    private Dictionary<CompletionItemKind, IImage?>? _icons;

    public Dictionary<CompletionItemKind, IImage?> Icons
    {
        get
        {
            if (_icons != null) return _icons;
            throw new NullReferenceException("TypeAssistanceIconStore not loaded yet!");
        }
        private set => _icons = value;
    }

    public Dictionary<string, IImage?> CustomIcons
    {
        get
        {
            if (_customIcons != null) return _customIcons;
            throw new NullReferenceException("TypeAssistanceIconStore not loaded yet!");
        }
        private set => _customIcons = value;
    }

    public void Load()
    {
        if (Application.Current == null) throw new NullReferenceException(nameof(Application.Current));

        Icons = new Dictionary<CompletionItemKind, IImage?>
        {
            {
                CompletionItemKind.Class,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Class") as IImage
            },
            {
                CompletionItemKind.Constant,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Constant") as IImage
            },
            {
                CompletionItemKind.Constructor,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Method") as IImage
            },
            {
                CompletionItemKind.Enum,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Enum") as IImage
            },
            {
                CompletionItemKind.EnumMember,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "EnumMember") as IImage
            },
            {
                CompletionItemKind.Event,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Event") as IImage
            },
            {
                CompletionItemKind.Field,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Field") as IImage
            },
            {
                CompletionItemKind.Function,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Method") as IImage
            },
            {
                CompletionItemKind.Interface,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Interface") as IImage
            },
            {
                CompletionItemKind.Keyword,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Keyword") as IImage
            },
            {
                CompletionItemKind.Method,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Method") as IImage
            },
            {
                CompletionItemKind.Module,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Module") as IImage
            },
            {
                CompletionItemKind.Operator,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Operator") as IImage
            },
            {
                CompletionItemKind.Property,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Property") as IImage
            },
            {
                CompletionItemKind.Snippet,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Snippet") as IImage
            },
            {
                CompletionItemKind.Struct,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Class") as IImage
            },
            {
                CompletionItemKind.Value,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "ValueType") as IImage
            },
            {
                CompletionItemKind.Variable,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Variable") as IImage
            },
            {
                CompletionItemKind.Reference,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Reference") as IImage
            },
            {
                CompletionItemKind.TypeParameter,
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "TypeParameter") as IImage
            }
        };

        CustomIcons = new Dictionary<string, IImage?>
        {
            {
                "Default",
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "BoxIcons.RegularCode") as
                    IImage
            },
            {
                "Signal",
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "PulseGreen") as IImage
            },
            { "Wait", Application.Current.FindResource(Application.Current.ActualThemeVariant, "Wait") as IImage },
            {
                "Package",
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Namespace") as IImage
            },
            {
                "ConvertType",
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "ConvertType") as IImage
            },
            {
                "Component",
                Application.Current.FindResource(Application.Current.ActualThemeVariant, "Component") as IImage
            }
        };
    }
}