# Lisible

**Voir ce qu’un logiciel lit dans un PDF, et pas seulement ce qui s’affiche.**

Lisible compare l’aperçu d’un PDF au texte extrait. Le projet est né d’un problème sur mon CV : des lignes semblaient n’apparaître qu’une fois, alors qu’elles se répétaient dans le texte extrait.

[Voir la fiche du projet sur mon portfolio](https://gurwan-le-dref.pages.dev/lisible.html)

## Essayer

**Prérequis :** [Git](https://git-scm.com/downloads) et le [SDK .NET 11](https://dotnet.microsoft.com/fr-fr/download/dotnet/11.0) (pas seulement le runtime). Procédure vérifiée sur Windows. Aucun compte GitHub n’est nécessaire pour cloner ce dépôt public.

Dans PowerShell ou le terminal de VS Code :

```powershell
git clone https://github.com/gusGiHub/Lisible.git
cd Lisible
dotnet run
```

Ouvrir [http://localhost:5187](http://localhost:5187) et cliquer sur **Essayer avec un exemple**. Ce CV fictif est généré par le code : la formation est placée avant l’expérience dans le flux du PDF, mais sous l’expérience dans la page. Deux occurrences de « MAINTENANCE LOGICIELLE » occupent le même emplacement.

- Cliquer sur une ligne répétée à gauche pour la localiser sur la page.
- Basculer entre **Flux PDF** et **Visuel estimé** pour comparer les deux ordres.
- Sélectionner un passage dans **Voir le texte complet** pour le surligner dans l’aperçu.

Garder le terminal ouvert pendant l’essai. Pour arrêter Lisible, utiliser `Ctrl+C`. Si le port 5187 est déjà utilisé, définir un port libre dans PowerShell avec `$env:LISIBLE_PORT = '5188'`, relancer `dotnet run` puis ouvrir [http://localhost:5188](http://localhost:5188). Si `dotnet run` indique qu’aucun SDK compatible n’est installé, vérifier la présence d’un SDK 11.x avec `dotnet --list-sdks`.

## Comment ça marche

| Composant | Rôle |
| --- | --- |
| `PdfAudit.cs` | Extrait les glyphes avec PdfPig, normalise les lignes et relie le texte extrait à ses coordonnées. |
| `PdfLayout.cs` | Estime l’ordre visuel à partir des positions, pour les mises en page simples ; détecte les emplacements superposés. |
| `PreviewStore.cs` | Conserve temporairement les aperçus en mémoire et rend les pages avec PDFium via PDFtoImage. |
| ASP.NET Core Razor Pages | Affiche l’analyse et sert les images et les repères ; JavaScript gère le zoom et la sélection. |

Les coordonnées sont converties en pourcentages de la page : le surlignage reste aligné quand l’aperçu est agrandi.

## Vérifier

```sh
dotnet run --project Lisible.csproj -- --self-test
dotnet run --project Lisible.csproj -- --inspect "exemple.pdf"
```

Le premier mode contrôle notamment la normalisation, la projection des coordonnées, les superpositions et plusieurs ordres de lecture. Le second écrit un résumé JSON de l’analyse.

## Limites et confidentialité

- Les répétitions ne sont pas forcément des erreurs : un en-tête peut revenir sur plusieurs pages. Une superposition ne prouve pas qu’un texte est invisible.
- L’ordre visuel reste une estimation. Si la disposition est ambiguë, l’interface conserve l’ordre du flux et explique pourquoi.
- Lisible ne fait pas d’OCR et n’attribue pas de score ATS.
- Dans la configuration fournie, l’application écoute uniquement en local. Les PDF chargés sont gardés temporairement en mémoire pour afficher l’aperçu, sans envoi à un service externe.
