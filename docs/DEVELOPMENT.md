# 開発者向けドキュメント

## 構成

| プロジェクト | 役割 |
|---|---|
| `src/KenketsuAutoFill.Core` | 共通ロジック（設定・資格情報ストア・回答の定義と保存・Selenium 操作・SubmitGuard） |
| `src/KenketsuAutoFill.Gui` | 配布する WPF アプリ（`KenketsuAutoFill.exe`） |
| `src/KenketsuAutoFill.Cli` | 開発用 CLI（ログイン確認、ブラウザ確認、模擬サイトの作成とテスト） |
| `tests/mock-assets` | 模擬サイトの部品（模擬マイページ・確認画面、画面の動きを再現する `mock.js`、jQuery / Modaal） |

### 主なファイル

- `Core/Answers/QuestionCatalog.cs` … 問診の全質問・選択肢の定義（実画面で確認した内容）。設定画面はこれから作る
- `Core/Answers/CountryLists.cs` … 15・16・18 の国・地域の選択肢
- `Core/Answers/AnswerStore.cs` … 回答の保存（DPAPI で暗号化）と、入力に使う形への変換
- `Core/Automation/QuestionnaireRunner*.cs` … 問診の各ページの入力。「入力内容確認」で停止
- `Core/Automation/SubmitGuard.cs` … 押してよいボタンの制限。最終送信の「確認」は完全一致で常に禁止
- `Core/appsettings.json` … URL・タイムアウト・ボタンの文言（秘密情報は書かない）

設計の詳細は [DESIGN.md](DESIGN.md) を参照。

## ビルド・実行

```powershell
dotnet build KenketsuAutoFill.slnx
dotnet run --project src/KenketsuAutoFill.Gui
```

配布用の単一 exe：

```powershell
dotnet publish src/KenketsuAutoFill.Gui/KenketsuAutoFill.Gui.csproj -c Release -p:Version=1.0.0 -o publish
```

`IncludeAllContentForSelfExtract` により、`appsettings.json` と Selenium Manager（`selenium-manager.exe`）も exe に入る。

## 模擬サイトでのテスト

事前問診は献血の当日しか開けず、送信すると同じ日はやり直せないため、本番画面を保存した HTML から模擬サイトを作ってテストする。

1. GUI の「テスト用に各画面の HTML をこの PC に保存する（開発用）」を有効にして、本番で「入力内容確認」まで進める
   （`%LOCALAPPDATA%\KenketsuAutoFill\captures\日時\` に保存。**回答などの個人情報を含むので共有しない**）
2. 模擬サイトを作る（省略時は最新の保存を使う）

   ```powershell
   dotnet run --project src/KenketsuAutoFill.Cli -- mock-build
   ```

3. テストする（`--saved` で設定画面に保存した回答、`--headed` でブラウザを表示）

   ```powershell
   dotnet run --project src/KenketsuAutoFill.Cli -- mock-test
   ```

- `tests/mock-site/` は日本赤十字社のサイトの HTML を含むので **リポジトリに入れない**（`.gitignore` 済み）
- 模擬サイトはサイトの CSS を読み込まないため、見た目や表示判定は本番と違う可能性がある

## リリース手順

1. `src/KenketsuAutoFill.Gui/KenketsuAutoFill.Gui.csproj` の `Version` を更新
2. `CHANGELOG.md` に `## vX.Y.Z` の節を追加
3. README のダウンロードリンクのバージョンを更新
4. コミットしてタグを push する

   ```powershell
   git tag vX.Y.Z
   git push origin master --tags
   ```

5. GitHub Actions（`.github/workflows/release.yml`）が単一 exe をビルドし、
   `CHANGELOG.md` の該当節と `.github/release-notes.md` から本文を組み立てて Release を作成する
