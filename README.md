# DnZip

DnZip は、複数のファイルやディレクトリを ZIP にまとめる .NET コマンドラインツールです。サブディレクトリの再帰収録やパスワードによる暗号化に対応しています。

Windows でコマンドラインから暗号化 ZIP を作成したい場合などに利用できます。

NuGet でグローバルツールまたはローカルツールとして配布しています。[DnZip on NuGet](https://www.nuget.org/packages/DnZip)

## 機能

- 1つ以上のファイルやディレクトリを ZIP にまとめる
- サブディレクトリを再帰的に収録する
- プロンプトで入力したパスワードで ZIP を暗号化する
- `zip -D` と同様にディレクトリエントリを省略する
- Windows のアーカイブツールとの互換性のため、エントリ名のエンコードに Shift_JIS を指定する

## インストール

グローバルツールとしてインストールする場合は、次のコマンドを実行します。

```sh
dotnet tool install --global DnZip
```

リポジトリにローカルツールとして追加する場合は、次のコマンドを実行します。

```sh
dotnet new tool-manifest
dotnet tool install DnZip
```

インストール済みのグローバルツールは、次のコマンドで更新できます。

```sh
dotnet tool update --global DnZip
```

## 使い方

### 構文

```sh
dnzip [options] <archiveFilePath> <sourcePath> [sourcePath...]
```

### 引数

出力先と収録元は位置引数で指定します。オプションは位置引数の前後に指定できます。

| 引数 | 説明 |
| -- | -- |
| `archiveFilePath` | ZIP の出力先。拡張子がなければ `.zip` を付け、指定済みの拡張子は維持します。 |
| `sourcePath` | 収録するファイルまたはディレクトリを1つ以上指定します。 |

ZIP内の名前は、相対パスの先頭の `./` または絶対パスのルートを除いた階層になります。同じパスを複数回指定しても収録は1件です。異なるパスが同じエントリ名になると、出力を変更せずに終了します。

### オプション

| オプション | 説明 |
| -- | -- |
| `-r`, `--recurse-paths` | サブディレクトリを再帰的に収録する |
| `-e`, `--encrypt` | パスワードを入力して ZIP を暗号化する |
| `-D`, `--no-dir-entries` | ディレクトリエントリを省略する |

ディレクトリを指定すると、既定ではそのディレクトリ自体を収録します。配下のファイルや空のサブディレクトリも収録するには `-r` を指定します。`-D` を併用すると、ファイルの階層を保ったままディレクトリエントリを省略します。

### 実行例

`a.txt` を収録した `output.zip` を作成します。

```sh
dnzip output a.txt
```

サブディレクトリを含めて ZIP を作成します。

```sh
dnzip output.zip ./data --recurse-paths
```

暗号化 ZIP を作成します。

```sh
dnzip output.zip ./data --encrypt
```

サブディレクトリを含めて暗号化 ZIP を作成します。

```sh
dnzip output.zip ./data --recurse-paths --encrypt
```

複数のファイルやディレクトリを1つの ZIP にまとめます。

```sh
dnzip output.zip ./docs ./src/appsettings.json ./assets --recurse-paths
```

`zip -D` と同様に、ディレクトリエントリを省略します。

```sh
dnzip output.zip ./data --recurse-paths --no-dir-entries
```

## 終了コードとパスワード入力

- 成功時は `0`、エントリ名の衝突時は `16`、その他の失敗時は `1` を返します。
- 指定した収録元が存在しない場合は、エラーを表示します。
- `--encrypt` を指定すると、確認のためパスワードを2回入力します。

## 開発コマンド

GNU Make と .NET 10 をビルドできる SDK を用意し、リポジトリのルートで実行します。

| コマンド | 内容 |
| --- | --- |
| `make` | ターゲットの一覧を表示する |
| `make build` | 依存関係を復元し、Release 構成でビルドする |
| `make test` | Release 構成で xUnit テストをすべて実行する |
| `make coverage` | カバレッジを `artifacts/coverage/` に出力する |
| `make pack` | NuGet ツールパッケージを `artifacts/packages/` に出力する |
| `make check` | フォーマット検査、ビルド、テスト、パッケージ作成を順に実行する |
