# Lecteur Film

Un lecteur vidéo léger pour Windows 10 et 11 (64 bits), basé sur [mpv](https://mpv.io) : 4K HDR, partage Wi-Fi vers le téléphone par QR code, télécommande, réglages d'image et 16 langues.

**[Site et téléchargement](https://naiker03.github.io/lecteur-film/)**

## Compiler

Rien à installer : le compilateur C# est fourni avec Windows.

1. Téléchargez `mpv-dev-x86_64-20261210-git-afd386480c.7z` depuis [cette version de mpv-winbuild-cmake](https://github.com/shinchiro/mpv-winbuild-cmake/releases/tag/20261210).
2. Placez `libmpv-2.dll` à la racine du dépôt.
3. Lancez `source\compiler.bat`. `LecteurFilm.exe` et `Installer-LecteurFilm.exe` sont créés à la racine.

## Traductions

Tous les textes sont dans `source/Langues.txt`, un par ligne, dans le même ordre pour chaque langue. Les traductions n'ont pas été relues par des locuteurs natifs : les corrections sont bienvenues.

## Licence

GPL 3 ou ultérieure, voir [LICENSE](LICENSE). L'installateur contient libmpv, dont le code source est disponible sur [mpv-player/mpv](https://github.com/mpv-player/mpv) (commit `afd386480c`).

La police du site, Archivo, est sous licence SIL Open Font License.
