# UI and behaviour

## Views and controls

UI files configure navigation, entity lists and forms, lookups, commands, and localized texts. Start with the [sample Base UI](../../Tests/NotFramework.Sample.Model/base.ui.yaml) and see what the [Product layer adds](../../Tests/NotFramework.Sample.Model/product.ui.yaml).

A lookup can expose quick search and filter features. The React list puts searches and filters in the URL so users can return to a filtered list or share a link. Applications can register custom React controls and select them through a feature's `control-source` style. See the [client documentation](../../Client/README.md) for control selection and registration.

## Workflows, rules, and events

Workflows run on the server and can pause for user input. The [sample workflows](../../Tests/NotFramework.Sample.Model/product.workflows.yaml) show a form command that confirms deactivation, a workflow that lets the user pick a station, and a menu command that calls a module service. For additional declarations, see the sample's [rules](../../Tests/NotFramework.Sample.Model/product.rules.yaml) and [events](../../Tests/NotFramework.Sample.Model/product.events.yaml).

## Themes

Set the accent in a layer's UI file or in the designer under **Overview** or **UI → Application**.

```yaml
accent: { "": teal, dark: cyan }
```

The empty key supplies the accent for themes without their own value. You can also use a single palette name such as `accent: teal` or a quoted hex colour such as `accent: "#12b886"`. A higher layer's all-theme accent replaces the lower layer's theme-specific accents. A higher layer that names individual themes overrides those themes only. The client uses its own primary colour when the layers specify no accent. The host application's React client selects the colour scheme through the `NotApp` prop `colorScheme`.

## Languages

Set languages in the hosted application's `.notproject` file. The designer exposes this under **Overview**.

```yaml
languages: [en, de, fr]
```

The first code is the invariant language. It supplies unqualified UI texts and the main column of localized properties. Other languages fall back to it and appear in declaration order. The default is `[en, de]`. The hosted project's list governs the application.

`AddNotLayers` configures the languages and `app.UseNotLanguages()` applies request localization. When upgrading an older host that hardcodes its language list with `UseRequestLocalization`, use `UseNotLanguages()` to pick up the project's list.

Changing the list requires a build and can change database columns. See [database updates](Database-Updates.md) before removing a language or changing the invariant language.

[Back to the wiki](Home.md)
