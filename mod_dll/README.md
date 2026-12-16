###### ENGLISH ######
# Installing MelonLoader and PrecinctMP
 
This guide explains how to install **MelonLoader** in *The Precinct*, then copy the PrecinctMP DLL into the game's `Mods` folder.
 
**Mod version: v0.8.9**
 
The `PrecinctMP.dll` and `LiteNetLib.dll` files in this folder match this version. Always use both DLLs from the same archive.
 
## 1. Requirements
 
- A legitimate copy of *The Precinct*;
- Windows;
- the compiled `PrecinctMP.dll` file;
- `LiteNetLib.dll`, included with the mod in case this dependency is not already installed;
- write access to the game folder.
 
The path used in the examples is:
 
```text
G:\SteamLibrary\steamapps\common\The Precinct
```
 
Replace it with the actual path of your installation.
 
## 2. Installing MelonLoader
 
1. Download MelonLoader from its official page:
   [github.com/LavaGang/MelonLoader](https://github.com/LavaGang/MelonLoader)
2. Run `MelonLoader.Installer.exe`, as administrator if needed.
3. In the installer, select the *The Precinct* executable.
 
   Example:
 
   ```text
   G:\SteamLibrary\steamapps\common\The Precinct\ThePrecinct.exe
   ```
 
4. Check that the selected game type matches the installed version. For this project, the game uses **IL2CPP**.
5. Click **Install**.
6. Launch the game once with MelonLoader.
7. Wait until you reach the main menu, then close the game.
 
This first launch lets MelonLoader create its folders and generate the IL2CPP assemblies the mod needs.
 
After this step, the following folder should exist:
 
```text
G:\SteamLibrary\steamapps\common\The Precinct\MelonLoader\Il2CppAssemblies
```
 
## 3. Installing PrecinctMP.dll
 
### Manual installation
 
1. Open the Visual Studio project's output folder, usually:
 
   ```text
   PrecinctMP\bin\Release\net6.0\
   ```
 
2. Find the file:
 
   ```text
   PrecinctMP.dll
   ```
 
3. Copy it into the game's `Mods` folder:
 
   ```text
   G:\SteamLibrary\steamapps\common\The Precinct\Mods\
   ```
 
4. If the `Mods` folder does not exist, create it with exactly this name.
 
If the project was built with its automatic copy script, `PrecinctMP.dll` is already in `Mods`. In that case, no manual copy is needed.
 
## 4. Installing LiteNetLib.dll
 
PrecinctMP also uses `LiteNetLib.dll`. If it is not already installed, copy it into:
 
```text
G:\SteamLibrary\steamapps\common\The Precinct\UserLibs\
```
 
Create the `UserLibs` folder if it does not exist.
 
The final installation should look like this:
 
```text
The Precinct\
├── ThePrecinct.exe
├── Mods\
│   └── PrecinctMP.dll
├── UserLibs\
│   └── LiteNetLib.dll
└── MelonLoader\
	└── Il2CppAssemblies\
```
 
## 5. Checking the installation
 
1. Launch *The Precinct*.
2. Wait for the main menu or load a save.
3. Press **F11** to show or hide the HUD.
4. Press **F8** to open the host window.
5. Press **F9** to open the join window.
 
If F8 or F9 works, MelonLoader has loaded the mod.
 
The main log file is here:
 
```text
The Precinct\MelonLoader\Latest.log
```
 
## 6. Troubleshooting
 
### The F8 and F9 windows do not appear
 
Check that:
 
- `PrecinctMP.dll` is in `The Precinct\Mods\`;
- the game is launched with MelonLoader;
- the DLL matches the current version of the project;
- `LiteNetLib.dll` is in `UserLibs`;
- `MelonLoader\Latest.log` contains no loading error.
 
### The `Il2CppAssemblies` folder is missing
 
Launch the game once with MelonLoader and wait for the main menu. If the folder is still not created, check your MelonLoader installation and the IL2CPP type selected in the installer.
 
### The game crashes on startup
 
Temporarily remove `PrecinctMP.dll` from the `Mods` folder, restart the game and check:
 
```text
The Precinct\MelonLoader\Latest.log
```
 
Do not copy the `src` folder into the game folder: `src` contains the project's source code. Only the compiled DLLs should be installed in `Mods` and `UserLibs`.
 



###### FRENCH ######
# Installer MelonLoader et PrecinctMP

Ce guide explique comment installer **MelonLoader** dans *The Precinct*, puis copier la DLL de PrecinctMP dans le dossier `Mods` du jeu.

**Version du mod : v0.8.9**

Les fichiers `PrecinctMP.dll` et `LiteNetLib.dll` présents dans ce dossier correspondent à cette version. Utilise toujours les deux DLL de la même archive.

## 1. Prérequis

- Une installation légitime de *The Precinct* ;
- Windows ;
- le fichier `PrecinctMP.dll` compilé ;
- `LiteNetLib.dll`, fourni avec le mod si cette dépendance n'est pas déjà présente ;
- les droits d'écriture dans le dossier du jeu.

Le chemin utilisé dans les exemples est :

```text
G:\SteamLibrary\steamapps\common\The Precinct
```

Remplace-le par le chemin réel de ton installation.

## 2. Installer MelonLoader

1. Télécharge MelonLoader depuis sa page officielle :
   [github.com/LavaGang/MelonLoader](https://github.com/LavaGang/MelonLoader)
2. Lance `MelonLoader.Installer.exe` en tant qu'administrateur si nécessaire.
3. Dans l'installateur, sélectionne l'exécutable de *The Precinct*.

   Exemple :

   ```text
   G:\SteamLibrary\steamapps\common\The Precinct\ThePrecinct.exe
   ```

4. Vérifie que le type de jeu sélectionné correspond à la version installée. Pour ce projet, le jeu utilise **IL2CPP**.
5. Clique sur **Install**.
6. Lance le jeu une première fois avec MelonLoader.
7. Attends d'arriver au menu principal, puis ferme le jeu.

Cette première exécution permet à MelonLoader de créer ses dossiers et de générer les assemblages IL2CPP nécessaires au mod.

Après cette étape, le dossier suivant doit exister :

```text
G:\SteamLibrary\steamapps\common\The Precinct\MelonLoader\Il2CppAssemblies
```

## 3. Installer PrecinctMP.dll

### Installation manuelle

1. Ouvre le dossier de sortie du projet Visual Studio, généralement :

   ```text
   PrecinctMP\bin\Release\net6.0\
   ```

2. Repère le fichier :

   ```text
   PrecinctMP.dll
   ```

3. Copie-le dans le dossier `Mods` du jeu :

   ```text
   G:\SteamLibrary\steamapps\common\The Precinct\Mods\
   ```

4. Si le dossier `Mods` n'existe pas, crée-le exactement avec ce nom.

Si le projet a été compilé avec son script de copie automatique, `PrecinctMP.dll` se trouve déjà dans `Mods`. Dans ce cas, aucune copie manuelle n'est nécessaire.

## 4. Installer LiteNetLib.dll

PrecinctMP utilise également `LiteNetLib.dll`. Si elle n'est pas déjà installée, copie-la dans :

```text
G:\SteamLibrary\steamapps\common\The Precinct\UserLibs\
```

Crée le dossier `UserLibs` s'il n'existe pas.

L'installation finale doit ressembler à ceci :

```text
The Precinct\
├── ThePrecinct.exe
├── Mods\
│   └── PrecinctMP.dll
├── UserLibs\
│   └── LiteNetLib.dll
└── MelonLoader\
	└── Il2CppAssemblies\
```

## 5. Vérifier l'installation

1. Lance *The Precinct*.
2. Attends le menu principal ou charge une partie.
3. Appuie sur **F11** pour afficher ou masquer le HUD.
4. Appuie sur **F8** pour ouvrir la fenêtre d'hébergement.
5. Appuie sur **F9** pour ouvrir la fenêtre de connexion.

Si F8 ou F9 fonctionne, MelonLoader a chargé le mod.

Le fichier de log principal se trouve ici :

```text
The Precinct\MelonLoader\Latest.log
```

## 6. En cas de problème

### Les fenêtres F8 et F9 n'apparaissent pas

Vérifie que :

- `PrecinctMP.dll` est bien dans `The Precinct\Mods\` ;
- le jeu est lancé avec MelonLoader ;
- la DLL correspond à la version actuelle du projet ;
- `LiteNetLib.dll` est bien dans `UserLibs` ;
- `MelonLoader\Latest.log` ne contient pas d'erreur de chargement.

### Le dossier `Il2CppAssemblies` est absent

Lance le jeu une fois avec MelonLoader et attends le menu principal. Si le dossier n'est toujours pas créé, vérifie l'installation de MelonLoader et le type IL2CPP sélectionné dans l'installateur.

### Le jeu plante au démarrage

Retire temporairement `PrecinctMP.dll` du dossier `Mods`, relance le jeu et consulte :

```text
The Precinct\MelonLoader\Latest.log
```

Ne copie pas le dossier `src` dans le dossier du jeu : `src` contient le code source du projet. Seules les DLL compilées doivent être installées dans `Mods` et `UserLibs`.
