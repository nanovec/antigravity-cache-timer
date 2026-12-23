# Antigravity Cache Timer — by [NanoVec](https://nanovec.dev)

スタンドアロン版の **Antigravity 2.0（GUI）** 向けに作った、ネイティブ Windows フローティングタイマーです。プロンプトキャッシュの **5 分 TTL カウントダウン**を画面の隅でひと目で確認できます。

## 特徴

- **ネイティブ `.exe`（WPF）** — `.vbs` も PowerShell も不要。外部 NuGet パッケージ依存ゼロで即起動します。
- **LLM トークン・クォータ消費ゼロ** — API ポーリング等は一切行いません。
- **外部通信ゼロ** — 完全にローカルのみで動作します。
- **プライバシー重視** — 会話履歴や SQLite DB の中身は一切開かず、ファイルの更新日時（`LastWriteTimeUtc`）のみを監視します。

## 機能

- NanoVec アイコン＋ステータスバッジ＋ドロップシャドウ＋リアルタイム進捗バーを備えた角丸ダークピル UI
- 以下のローカルセッションフォルダの更新を自動検知して `5:00` にリセット
  - `%USERPROFILE%\.gemini\antigravity\conversations`
  - `%USERPROFILE%\.gemini\antigravity-ide\conversations`
- 残り時間に応じたカラー変化（NanoVec タスクトレイアイコンのステータスバッジも連動）
  - **グリーン**: 通常（残り 60 秒超）
  - **アンバー**: 警告（残り 60 秒以下）
  - **レッド**: 期限間近（残り 20 秒以下）または期限切れ（`EXPIRED 0:00`）
- **左クリック**で手動リセット、**ドラッグ**で好きな位置へ移動（位置は `config.json` に自動保存）、**ロゴ / `nanovec.dev` クリック**またはメニューから [nanovec.dev](https://nanovec.dev) へアクセス可能

## ビルド方法

Windows 上の .NET 10 SDK でビルドできます。

```powershell
dotnet build -c Release -o .\dist
```

単一 `.exe` にまとめる場合:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o .\publish
```

出力された `AntigravityCacheTimer.exe` をそのままダブルクリックして起動してください。  
Windows 起動時に自動起動したい場合は、`AntigravityCacheTimer.exe` のショートカットを `Win+R` → `shell:startup` フォルダに入れます。

## 設定項目 (`config.json`)

初回起動時に `.exe` と同じフォルダに自動生成されます。

| キー | デフォルト | 説明 |
| --- | --- | --- |
| `ttlSeconds` | `300` | カウントダウン秒数（デフォルト 5 分） |
| `warningSeconds` | `60` | アンバー（警告）に切り替える残り秒数 |
| `criticalSeconds` | `20` | レッド（期限間近）に切り替える残り秒数 |
| `pollIntervalMs` | `1500` | ファイル更新日時（メタデータのみ）の確認間隔（ms） |
| `alwaysOnTop` | `true` | 常に最前面に表示するか |
| `watchPaths` | `[]` | 監視するフォルダまたはファイルのパス（`~`・`%USERPROFILE%` 対応）。空で自動検出 |

## リンク

- [NanoVec (nanovec.dev)](https://nanovec.dev)

## ライセンス

MIT
