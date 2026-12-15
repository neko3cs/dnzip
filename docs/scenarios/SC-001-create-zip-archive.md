# SC-001: 複数のファイル・ディレクトリから ZIP を作成する

## ステータス（Status）

Active

## 概要

利用者が複数のファイルおよびディレクトリを指定し、必要に応じて再帰収録（`-r`）やディレクトリエントリ省略（`-D`）を組み合わせて新しい ZIP を作成する。完了時は指定先に ZIP が公開され、展開して元の階層と内容を復元できる。

## 業務フロー

```mermaid
flowchart TD
    Start["利用者が入力パス・出力先・オプションを指定して dnzip を実行"] --> Resolve["DnZip が入力パスを探索し収録対象を確定"]
    Resolve --> AnyTarget{"収録対象または読み取り不能ファイルあり？"}
    AnyTarget -- "いいえ（対象ゼロ）" --> Nothing["警告・エラーを通知し ZIP を作らず終了 (終了コード 12)"]
    AnyTarget -- "はい" --> Write["一時ファイルへ ZIP を書き込み・確定"]
    Write --> Unreadable{"読み取り不能な入力をスキップした？"}
    Unreadable -- "いいえ" --> Success["追加エントリを表示し終了 (終了コード 0)"]
    Unreadable -- "はい" --> Partial["警告と追加エントリを表示し終了 (終了コード 18)"]
    Success --> Verify["利用者が収録内容を確認し共有・保管する"]
    Partial --> Verify
```

## 手順

1. 利用者が、出力先パス・1 つ以上の入力パス（ファイルまたはディレクトリ）・必要に応じて `-r` や `-D` を指定して `dnzip` を実行する。
   - 1a. 未知のオプションや異なる入力パス間の同名衝突がある場合、DnZip はエラーを表示し ZIP を作成せず終了コード `16` で終了する。
2. DnZip が各入力パスの存在を確認し、収録対象とエントリ名を解決する。
   - 2a. 存在しない入力パスがある場合は標準エラー出力へ警告を出し、残りの入力を処理する。
   - 2b. すべての入力が見つからない、または `-D` 指定かつファイル対象がゼロなど処理対象がゼロの場合は、エラーを表示し ZIP を作成せず終了コード `12` で終了する。
3. DnZip が一時ファイルへ各エントリを書き込み、完了後に出力先へ確定して追加エントリを標準出力に表示する。
   - 3a. 見つかった入力ファイルを読み取り用に開けない場合は標準エラー出力へ警告を出してスキップし、読めた範囲（すべて読み取り不能なら空の ZIP）を確定して終了コード `18` で終了する。
   - 3b. 出力先の親ディレクトリが存在しないなど出力を作成できない場合は、エラーを表示し終了コード `15` で終了する。
4. 利用者または呼び出し元スクリプトが終了コードと出力を確認し、ZIP を展開して内容を検証する。

## 合格条件（Given-When-Then）

```gherkin
Scenario: ファイルとディレクトリを再帰的に ZIP にまとめる
  Given 作業ディレクトリにファイル "a.txt" とサブディレクトリ "data/sub/b.txt" および空ディレクトリ "data/empty" がある
  When 利用者が "dnzip out a.txt data -r" を実行する
  Then 終了コード 0 で "out.zip" が作成される
  And "a.txt"、"data/"、"data/sub/"、"data/sub/b.txt"、"data/empty/" が元の内容で取り出せる

Scenario: ディレクトリエントリを省略して ZIP を作成する
  Given 作業ディレクトリに "data/sub/b.txt" と空ディレクトリ "data/empty" がある
  When 利用者が "dnzip out.zip data -r -D" を実行する
  Then 終了コード 0 で "out.zip" が作成される
  And "data/sub/b.txt" が収録され、ディレクトリエントリは含まれない

Scenario: 一部の入力が存在しない場合は警告して残りを収録する
  Given 作業ディレクトリに "a.txt" があり "missing.txt" は存在しない
  When 利用者が "dnzip out.zip missing.txt a.txt" を実行する
  Then 終了コード 0 で "out.zip" が作成される
  And 標準エラー出力に "missing.txt" の警告が表示され、"out.zip" に "a.txt" が収録される

Scenario: 収録対象がゼロの場合は ZIP を作成せず終了する
  Given 作業ディレクトリに "missing.txt" は存在しない
  When 利用者が "dnzip out.zip missing.txt" を実行する
  Then 終了コード 12 で終了し、"out.zip" は作成されない

Scenario: 見つかった入力ファイルが読み取り不能な場合は警告して終了コード 18 で終了する
  Given 作業ディレクトリに読み取り不能な "locked.txt" と読み取り可能な "a.txt" がある
  When 利用者が "dnzip out.zip a.txt locked.txt" を実行する
  Then 終了コード 18 で "out.zip" が確定される
  And 標準エラー出力に "locked.txt" の警告が表示され、"out.zip" に "a.txt" が収録される
```

## 関連する機能要件・受け入れ基準

- [機能要件と受け入れ基準](../requirements.md#機能要件と受け入れ基準): `F-01`、`F-02`、`F-03`、`F-05`
