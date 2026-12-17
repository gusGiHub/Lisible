# Lisible

**Analyse locale de la couche texte d’un PDF · C# / ASP.NET Core**

Lisible met côte à côte une page PDF et le texte qu’un programme en extrait. Il aide à repérer des lignes répétées, à les retrouver dans la page et à comparer l’ordre du flux PDF avec l’ordre de lecture estimé à l’écran.

J’ai créé cet outil après avoir découvert que le texte extrait de mon CV contenait des lignes en double, alors que le document semblait normal à l’écran.

[Voir la démonstration vidéo](https://gurwan-le-dref.pages.dev/assets/media/lisible-parcours.mp4) · [Lire la fiche du projet](https://gurwan-le-dref.pages.dev/lisible.html)

## Essayer

**Prérequis :** [Git](https://git-scm.com/downloads) et le [SDK .NET 11](https://dotnet.microsoft.com/en-us/download/dotnet/11.0). Le runtime .NET seul ne suffit pas pour compiler le projet. La procédure a été vérifiée sur Windows depuis un clone vierge.

Dans PowerShell ou le terminal de VS Code :

```powershell
git clone https://github.com/gusGiHub/Lisible.git
cd Lisible
dotnet run
```

Ouvrir [http://localhost:5187](http://localhost:5187), puis cliquer sur **Essayer avec un exemple**. Le CV fictif est généré par l’application : la formation est placée avant l’expérience dans le flux, mais apparaît plus bas sur la page. Deux occurrences de « MAINTENANCE LOGICIELLE » occupent le même emplacement.

1. Cliquer sur une ligne répétée pour afficher son emplacement dans l’aperçu.
2. Basculer entre **Flux PDF** et **Visuel estimé** pour comparer les deux ordres.
3. Dans **Voir le texte complet**, sélectionner un passage pour le retrouver dans la page.

Pour analyser un autre fichier, utiliser **Choisir un fichier**. Laisser le terminal ouvert pendant l’essai et utiliser `Ctrl+C` pour arrêter le serveur. Si le port est occupé, exécuter `$env:LISIBLE_PORT = '5188'`, relancer `dotnet run` puis ouvrir [http://localhost:5188](http://localhost:5188). Pour vérifier que le SDK est installé, utiliser `dotnet --list-sdks`.

## Architecture

| Composant | Responsabilité |
| --- | --- |
| [`PdfAudit.cs`](PdfAudit.cs) | Lit le texte et les glyphes avec **PdfPig**, normalise les lignes et relie les caractères extraits à leurs coordonnées. |
| [`PdfLayout.cs`](PdfLayout.cs) | Estime l’ordre visuel à partir des positions, détecte les occurrences qui se superposent et génère le CV de démonstration. |
| [`PreviewStore.cs`](PreviewStore.cs) | Place les PDF dans un cache mémoire temporaire et rend les pages en PNG avec **PDFium**, via **PDFtoImage**. |
| [Razor Pages](Pages/Index.cshtml) et [JavaScript](wwwroot/preview.js) | Affichent les résultats ; le navigateur gère le zoom et synchronise la sélection de texte avec l’aperçu. |

Les rectangles de surlignage sont exprimés en pourcentage de la page. Ils restent alignés quand l’aperçu change de taille, sans recalculer la position des glyphes dans le navigateur.

## Vérification

```powershell
dotnet run -- --self-test
dotnet run -- --inspect "C:\chemin\vers\document.pdf"
```

L’auto-test vérifie notamment la normalisation des lignes, la conversion des coordonnées, les superpositions et le repli sur le flux PDF lorsque l’ordre visuel est ambigu. Le mode `--inspect` fournit un rapport JSON sans ouvrir l’interface. Le workflow [GitHub Actions](.github/workflows/verify.yml) compile le projet en mode Release et lance l’auto-test.

## Limites et confidentialité

- L’ordre visuel est une **estimation** pour des mises en page simples. Si le résultat est ambigu, Lisible conserve l’ordre du flux et indique pourquoi.
- Une ligne répétée peut être un en-tête légitime. Une superposition de coordonnées ne prouve pas qu’un texte est invisible.
- Les PDF scannés sans couche texte ne sont pas analysés par OCR. L’outil ne prédit pas le résultat d’un filtre ATS.
- Les imports sont limités à **10 Mio et 25 pages**. Le serveur écoute uniquement en local ; les documents importés restent dans son cache mémoire au maximum 15 minutes et ne sont envoyés à aucun service externe.
