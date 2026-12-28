# Actor Morpher v0.0.0.62

## 日本語

### v0.0.0.62

- キャラメイクの「色・装飾」に、アウラ専用の「鱗」を追加しました。顔・体・角・尻尾の鱗をまとめて染められます。
- 「メッシュ」をONにすると、鱗の明るい部分に2色目を入れられます。
- 「鱗の色だけ元に戻す」で、ほかのキャラメイクを変えずに鱗の色をリセットできます。

### v0.0.0.61

- Actor一覧の「キャラメイク」と「装備」で、それぞれの変更だけを元に戻せるようになりました。
- 「すべて元に戻す」で、選択したActorの変更をすべて取り消し、ピン留めも解除できます。
- モデル検索で自分に適用した外見や装備が、元に戻しても残ることがある問題を修正しました。
- 自分のキャラメイクを元に戻しても、髪・肌・目などに設定した自由色が残る問題を修正しました。

### v0.0.0.60

- キャラメイク画面のレイアウトと操作性を見直しました。
- 身長と胸囲の「限界突破」をActorごとに設定できるようになりました。
- モデル検索の3Dプレビューを高速化し、描画とドラッグ操作を改善しました。対応モデルでは待機ポーズや「顔アップ」も確認できます。
- Actor一覧の絞り込みと表示件数を修正しました。
- ジョブ変更後に、変更・ピン留めした武器や染色が残る問題を修正しました。

### v0.0.0.59

- 装備のメタリックをOFFにしても、コピー元の染料の光沢が残る問題を修正しました。OFFでは色を保ち、質感だけを無染色時の状態に戻します。
- 装備の染色画面で、染料の色と質感に戻す操作と、装備のオリジナルカラー（無染色）に戻す操作を分けました。
- キャラメイクの自由色で、肌や髪などの色をHEXコードでコピー・貼り付けできるようになりました。
- グループポーズに入ると、ミニオンの装備がピン留め前の状態に戻ることがある問題を修正しました。

### v0.0.0.58

- プレイヤーキャラのピン留めを解除してジョブを変更したあと、フィールド移動で前のジョブの武器が再表示される問題を修正しました。

### v0.0.0.57

- プレイヤーキャラで非表示にした頭装備が、フィールド移動後に表示される問題を修正しました。
- ミニオンの切り替え時に、次のミニオンが出る前にピンが反映され、同じ外見が二度表示される問題を修正しました。

### v0.0.0.56

- 「変更済みをピン留め」が全エリアに対応しました。全ピン解除後も、同じセッションで変更した別エリアのNPCの装備・キャラメイクを再保存できます。
- NPCが再表示されたとき、ピン留めした装備が反映されるまでの待ち時間を短縮しました。
- プレイヤーの武器ピンは、保存時と同じジョブでのみ有効になります。既存のピンで武器も固定するには、そのジョブでピン留めし直してください。
- NPCの外見を自分に適用したあと、「元の状態に復元」で自キャラに戻れないことがある問題を修正しました。ジョブ変更時の武器に加え、ピン留めしていないときはジョブ・装備変更時に頭装備の表示とフェイスアクセサリーもゲーム側の設定に戻ります。
- 別のActorを選択・ピン留めしたあとも、キャラメイクの「元に戻す」で変更前の状態に戻せるようにしました。
- BuddyRiderでバディチョコボに乗せたNPCが、装備の貼り付けで消えることがある問題を修正しました。

### v0.0.0.55

- ヒューマン系Actorのキャラメイク編集を追加しました。「基本・体型／顔／髪／色・装飾」に整理し、顔・髪型は画像から選べます。変更は操作中に反映されます。
- 性別はアイコンで選択でき、ボディタイプは種族・部族・性別に応じた候補を表示します。色はゲーム内パレットと自由色を切り替えられます。
- プレイヤーやNPCのキャラメイク・装備を、ヒューマン系Actor間で個別にコピー＆ペーストできます。デミヒューマン・モンスターは対象外です。
- 一括装備のコピー元一覧にコピー／貼り付けを追加しました。貼り付けはコピー元を更新し、対象Actorへの適用は従来の適用操作で行います。武器は一括装備の対象外です。
- モデル検索のヒューマン系モデルに装備・キャラメイクのコピーボタンを追加し、「自分に適用／ターゲットに適用」を詳細の上部へ移動しました。
- Actor一覧に「自分から近い順」を追加し、ゲーム内でターゲット中のActorをマークで表示します。
- 一覧で選択したActorの頭上に、名前付きの専用マーカーを表示します。表示モデルやカメラに応じた位置調整、画面外での非表示に対応しました。
- Actor一覧の描画とピン留め状態の確認処理を軽量化しました。
- ピン留めをログイン中のプレイヤーキャラごとに保存し、別キャラへの切り替えや再ログイン・ゲーム再起動時の保持を改善しました。
- 他プラグインでNPC化したミニオンや、マウント・バディチョコボに表示したNPCのピン留め保持と、再表示直後の反映を改善しました。
- ゲームデータ上の名前と元の外見が一致するヒューマン系の同一NPCグループでは、内部IDが異なるNPCにも装備・染色・キャラメイクを自動共有します。旧ピン留めも対象です。
- 同一NPCグループの1体でピン留めを解除すると、グループ全体の共有を停止します。他の個別ピンは残り、共有停止の状態も保存されます。
- 身長・胸囲などの編集で装備が外れる、キャラクターが消える、適用したNPCの外見が元へ戻る問題を修正し、不要な再読み込みとちらつきを減らしました。
- 性別変更時に対応する顔モデルがない場合は、変更先の顔タイプ1へ切り替えます。

### ご利用時の補足

- キャラメイク・装備のコピー＆ペーストはプラグイン内で使用します。一括装備からコピーした内容には武器を含みません。
- 以前のバージョンで保存したミニオンのピン留めが引き継がれない場合は、現在のミニオンを再度ピン留めしてください。

### v0.0.0.54

- エリア移動やNPCの再表示時に、ピン留めした装備を引き継ぐ処理と反映速度を改善しました。
- 頭装備の詳細設定を追加しました。頭装備の表示、バイザー、ヴィエラの耳を切り替えられます。
- 頭装備を非表示にしても、装備と染色を保持するよう修正しました。再表示すると同じ装備に戻ります。
- ミラージュプレートを利用可能なエリアで自動取得し、キャラクター別に保存します。取得後はエリア移動・再起動後も使え、最終取得日時を確認できます。
- フェイスアクセサリーの選択を「すべて／お気に入り」に整理しました。

### v0.0.0.53

- ピン留め中にジョブを変更すると、キャラクターのリロードが繰り返されることがある不具合を修正しました。

### v0.0.0.52

- 装備選択画面を見やすくしました。アイコンを大きくし、名前・番号・ILの表示と選択時の赤背景を整えました。
- 装備を番号順に並べ、「すべて／おしゃれ／お気に入り」で探せるようにしました。おしゃれ装備は装備レベル1・IL1が対象です。
- Actorの詳細を整理しました。キャラメイク情報を見やすくし、細かな情報は折り畳めます。バトルNPC番号（BNpcBase）も表示します。
- Actor一覧で、防具・アクセサリー・武器・サブ武器の染色1・2を自由な色に変更できます。色は操作中に反映されます。右クリックで染色なしにできます。
- メタリックのON／OFFを追加しました。ゲームのメタリック染料をもとに色と光沢を表現します。自由色にも対応し、一括装備のコピー元にも設定できます。
- リリースノートを短く、分かりやすくしました。

## English

### v0.0.0.62

- For Au Ra, “Character creation” now includes “Scales” under “Colors / Features”. You can recolor the scales on the face, body, horns, and tail all at once.
- Turn on “Highlights” to add a second color to the brighter areas of the scales.
- Use “Reset scale colors only” to restore the original scale colors without changing anything else.

### v0.0.0.61

- In the Actors list, you can now reset changes to “Character creation” and “Equipment” separately.
- “Restore All” undoes all changes to the selected actor and unpins them.
- Fixed an issue where appearance or equipment applied to your character through Model Search could remain after a reset.
- Fixed an issue where resetting your character’s appearance left custom colors on hair, skin, eyes, and other features.

### v0.0.0.60

- Updated the layout and controls in the character editor.
- You can now enable “Extend range” for height and bust size separately for each actor.
- Improved 3D preview performance, rendering, and drag controls in Model Search. Supported models now show idle poses and offer a face close-up.
- Fixed filtering and result counts in the Actors list.
- Fixed an issue where edited or pinned weapons and their dyes could carry over after a job change.

### v0.0.0.59

- Fixed a metallic sheen from copied dyes persisting when Metallic was set to OFF. OFF now keeps the selected color and restores the item’s undyed finish.
- The equipment dye panel now has separate options to restore the dye’s color and finish or return the item to its original undyed color.
- You can now copy and paste HEX codes for skin, hair, and other colors in the character editor’s custom color picker.
- Fixed an issue where minions could revert to their default outfit when entering Group Pose even with an outfit pinned.

### v0.0.0.58

- Fixed weapons from the previous job reappearing after unpinning a player character, switching jobs, and changing areas.

### v0.0.0.57

- Fixed hidden headgear reappearing on player characters after changing areas.
- Fixed pinned minion appearances showing twice during a switch. Pins now apply when the incoming minion spawns.

### v0.0.0.56

- Pin modified actors now includes all areas. After clearing all pins, you can re-pin NPC equipment and customization changed in another area during the same session.
- Pinned equipment is reapplied sooner when NPCs reappear.
- Player weapons only stay pinned for the job they were saved on. To pin weapons from an older appearance again, re-pin it on the intended job.
- Fixed cases where you could not restore your character after applying an NPC appearance. Weapons now update on job change. When the appearance is unpinned, job or gear changes also restore the game's headgear visibility and facewear settings.
- Reset edits now restores customization to its pre-edit state even after selecting or pinning another actor.
- Fixed NPCs disappearing when pasting equipment onto them while they were riding a companion chocobo through BuddyRider.

### v0.0.0.55

- Added character customization for Human actors, organized into Body, Face, Hair, and Colors & Features. Choose faces and hairstyles from images. Changes appear as you edit.
- Select gender with icons. Body type choices follow the actor's race, clan, and gender. Switch between the game palette and custom colors.
- Copy and paste character customization and equipment separately between Human player characters and NPCs. Demihumans and monsters are not supported.
- Added Copy and Paste to the Bulk Outfit source list. Pasting updates the source; use the existing Apply action to apply it to actors. Bulk Outfit does not include weapons.
- Added equipment and customization copy buttons for Human models in Model Search. Moved Apply to Yourself and Apply to Target to the top of the details panel.
- Added a Nearest to You sort order to the Actor list and a mark for the actor currently targeted in the game.
- Added a named marker above the actor selected in the list. Its position follows the displayed model and camera, and it is hidden when outside the screen.
- Reduced the work needed to draw the Actor list and check pin states.
- Pins are saved separately for each logged-in player character. Improved retention when switching characters, logging in again, or restarting the game.
- Improved pin retention and reapplication after reappearance for minions turned into NPCs by other plugins, and NPCs displayed on mounts or companion chocobos.
- Equipment, dyes, and customization are shared automatically across different internal IDs in the same Human NPC group when their original game-data names and appearances match. Existing pins are included.
- Unpinning one member stops sharing for the entire NPC group. Other individual pins remain, and the stopped sharing state is saved.
- Fixed cases where editing height, bust size, or similar settings removed equipment, made the character disappear, or reverted an applied NPC appearance. Reduced unnecessary reloads and flickering.
- When changing gender, if the same face model is unavailable, the face switches to Type 1 for the new gender.

### Usage notes

- Character customization and equipment copy/paste is used within the plugin. Equipment copied from Bulk Outfit does not include weapons.
- If a minion pin saved by an older version is not carried over, pin the currently displayed minion again.

### v0.0.0.54

- Improved how pinned equipment is retained and reapplied when changing areas or when NPCs reappear.
- Added headgear settings for visibility, visor position and Viera ears.
- Hiding headgear now keeps the selected equipment and dyes. Showing it again restores the same appearance.
- Glamour plates are collected automatically in supported areas and saved separately for each character. Once saved, they remain available after changing areas or restarting. The last acquisition time is shown.
- Simplified the facewear picker to All and Favorites.

### v0.0.0.53

- Fixed an issue where changing jobs with an actor pinned could cause the character to reload repeatedly.

### v0.0.0.52

- Improved the equipment picker with larger icons, clearer names, model numbers and item levels, and an aligned red selection background.
- Equipment is sorted by model number. Browse All, Fashion or Favorites. Fashion includes equipment with equip level 1 and item level 1.
- Simplified Actor details. Character-creation information is easier to find, extra details can be collapsed, and Battle NPC IDs (BNpcBase) are shown.
- Choose any color for both dye channels on armor, accessories, mainhand and offhand weapons in the Actor list. Changes appear as you edit. Right-click for No Dye.
- Added metallic ON/OFF. Colors and shine use the game's metallic dyes as a reference, with support for custom colors and the Bulk Outfit source.
- Made Release Notes shorter and easier to read.

## Deutsch

### v0.0.0.62

- In der „Charaktergestaltung“ finden Sie unter „Farben / Merkmale“ die neue Option „Schuppen“ für Au Ra. Damit können Sie die Schuppen an Gesicht, Körper, Hörnern und Schwanz auf einmal färben.
- Aktivieren Sie „Akzente“, um den helleren Bereichen der Schuppen eine zweite Farbe zu geben.
- Mit „Nur Schuppenfarben zurücksetzen“ stellen Sie die ursprünglichen Schuppenfarben wieder her. Alle anderen Einstellungen bleiben erhalten.

### v0.0.0.61

- In der Akteurliste lassen sich Änderungen an der Charaktergestaltung und der Ausrüstung jetzt getrennt zurücksetzen.
- Mit „Alles zurücksetzen“ machen Sie alle Änderungen am ausgewählten Akteur rückgängig und lösen seine Anheftung.
- Aussehen oder Ausrüstung aus der Modellsuche blieben beim eigenen Charakter nach dem Zurücksetzen manchmal erhalten. Dieser Fehler wurde behoben.
- Beim Zurücksetzen der Charaktergestaltung des eigenen Charakters blieben frei gewählte Farben etwa für Haare, Haut und Augen erhalten. Dieser Fehler wurde behoben.

### v0.0.0.60

- Die Charaktergestaltung hat ein übersichtlicheres Layout und lässt sich einfacher bedienen.
- „Bereich erweitern“ lässt sich für jeden Akteur getrennt für Größe und Brustumfang aktivieren.
- Die 3D-Vorschau in der Modellsuche läuft flüssiger. Darstellung und Drehung per Maus wurden verbessert. Je nach Modell sind Ruheposen und Nahaufnahmen des Gesichts verfügbar.
- Filter und Trefferzahl in der Akteurliste wurden korrigiert.
- Geänderte oder angeheftete Waffen und deren Färbung blieben nach einem Jobwechsel gelegentlich sichtbar. Dieser Fehler wurde behoben.

### v0.0.0.59

- Der metallische Glanz kopierter Farbstoffe blieb manchmal trotz ausgeschaltetem Metalleffekt erhalten. Beim Ausschalten bleibt nun die gewählte Farbe erhalten und die Oberfläche sieht wieder aus wie beim ungefärbten Gegenstand.
- Beim Färben der Ausrüstung können Sie jetzt zwischen zwei Optionen wählen. Sie können Farbe und Glanz des Farbstoffs wiederherstellen oder zur Originalfarbe des ungefärbten Gegenstands zurückkehren.
- Bei der Charaktergestaltung können Sie jetzt HEX-Codes für Haut-, Haar- und andere Farben in der freien Farbauswahl kopieren und einfügen.
- Ein Fehler wurde behoben, durch den Begleiter beim Wechsel in den Gruppenfotomodus manchmal wieder ihre Standardausrüstung statt der angehefteten Ausrüstung trugen.

### v0.0.0.58

- Ein Fehler wurde behoben, durch den beim Gebietswechsel die Waffen des vorherigen Jobs wieder sichtbar wurden, nachdem die Anheftung eines Spielercharakters gelöst und der Job gewechselt worden war.

### v0.0.0.57

- Ein Fehler wurde behoben, durch den ausgeblendete Kopfbedeckungen von Spielercharakteren nach einem Gebietswechsel wieder sichtbar wurden.
- Ein Fehler wurde behoben, durch den das angeheftete Aussehen beim Wechsel des Begleiters zweimal erschien. Die Anheftung wird jetzt beim Erscheinen des neuen Begleiters angewendet.

### v0.0.0.56

- Die Sammelfunktion zum Anheften geänderter Akteure berücksichtigt jetzt alle Gebiete. Nach dem Lösen aller Anheftungen lassen sich die Ausrüstung und Charakteranpassung von NPCs, die in derselben Sitzung in einem anderen Gebiet geändert wurden, erneut anheften.
- Angeheftete Ausrüstung wird beim Wiedererscheinen von NPCs schneller angewendet.
- Waffen von Spielercharakteren bleiben nur für den Job angeheftet, mit dem sie gespeichert wurden. Heften Sie ältere Einträge mit dem gewünschten Job erneut an, um auch die Waffen wieder anzuheften.
- Ein Fehler bei der Wiederherstellung des eigenen Charakters nach dem Anwenden eines NPC-Aussehens wurde behoben. Waffen wechseln jetzt mit dem Job. Ist das Aussehen nicht angeheftet, übernimmt ein Job- oder Ausrüstungswechsel auch die Spieleinstellungen für die Sichtbarkeit der Kopfbedeckung und für Gesichtsaccessoires.
- In der Charakteranpassung funktioniert „Zurücksetzen“ auch nach dem Auswählen oder Anheften eines anderen Akteurs.
- Ein Fehler wurde behoben, durch den mit BuddyRider auf einen Mitstreiter-Chocobo gesetzte NPCs beim Einfügen von Ausrüstung verschwinden konnten.

### v0.0.0.55

- Die Charakteranpassung für Akteure der Kategorie Human wurde hinzugefügt, aufgeteilt in Körper, Gesicht, Haare sowie Farben und Merkmale. Gesichter und Frisuren lassen sich anhand von Bildern auswählen. Änderungen werden während der Bearbeitung angewendet.
- Das Geschlecht wird über Symbole gewählt. Die verfügbaren Körpertypen richten sich nach Volk, Stamm und Geschlecht. Für Farben stehen die Spielpalette und freie Farben zur Auswahl.
- Charakteranpassung und Ausrüstung können getrennt zwischen Spielercharakteren und NPCs der Kategorie Human kopiert und eingefügt werden. Demihumane und Monster werden nicht unterstützt.
- Die Quellliste für Massen-Outfits bietet jetzt Kopieren und Einfügen. Einfügen aktualisiert die Quelle; die Übertragung auf Akteure erfolgt über die bisherige Anwenden-Aktion. Massen-Outfits enthalten keine Waffen.
- Die Modellsuche bietet bei Human-Modellen Schaltflächen zum Kopieren von Ausrüstung und Charakteranpassung. Auf sich selbst anwenden und Auf Ziel anwenden stehen jetzt oben in den Details.
- Die Akteurliste kann nach Entfernung zum eigenen Charakter sortiert werden. Das aktuelle Ziel im Spiel wird markiert.
- Über dem in der Liste ausgewählten Akteur erscheint eine Markierung mit Namen. Ihre Position richtet sich nach dem angezeigten Modell und der Kamera; außerhalb des Bildschirms wird sie ausgeblendet.
- Die Darstellung der Akteurliste und die Prüfung des Anheftungsstatus wurden ressourcenschonender gestaltet.
- Anheftungen werden für jeden angemeldeten Spielercharakter getrennt gespeichert. Ihre Übernahme bei Charakterwechseln, erneuter Anmeldung und Spielneustarts wurde verbessert.
- Anheftungen und ihre erneute Anwendung wurden für durch andere Plugins in NPCs verwandelte Begleiter sowie für NPCs auf Reittieren oder Mitstreiter-Chocobos verbessert.
- Ausrüstung, Färbungen und Charakteranpassung werden automatisch zwischen verschiedenen internen IDs derselben NPC-Gruppe der Kategorie Human geteilt, wenn Namen und ursprüngliches Aussehen in den Spieldaten übereinstimmen. Bestehende Anheftungen sind eingeschlossen.
- Wird die Anheftung eines Gruppenmitglieds gelöst, endet die gemeinsame Nutzung für die gesamte NPC-Gruppe. Andere individuelle Anheftungen bleiben erhalten. Auch der beendete Freigabestatus wird gespeichert.
- Fehler wurden behoben, durch die Änderungen an Größe, Oberweite oder ähnlichen Werten Ausrüstung entfernten, den Charakter unsichtbar machten oder ein angewendetes NPC-Aussehen zurücksetzten. Unnötige Neuladevorgänge und Flackern wurden reduziert.
- Ist beim Geschlechtswechsel dasselbe Gesichtsmodell nicht verfügbar, wird Gesichtstyp 1 des neuen Geschlechts gewählt.

### Hinweise zur Verwendung

- Kopieren und Einfügen von Charakteranpassung und Ausrüstung erfolgt innerhalb des Plugins. Aus Massen-Outfits kopierte Ausrüstung enthält keine Waffen.
- Wird eine mit einer älteren Version gespeicherte Begleiter-Anheftung nicht übernommen, heften Sie den aktuell angezeigten Begleiter erneut an.

### v0.0.0.54

- Die Übernahme und erneute Anwendung angehefteter Ausrüstung bei Gebietswechseln und beim Wiedererscheinen von NPCs wurde verbessert.
- Neue Kopfbedeckungsoptionen: Sichtbarkeit, Visierstellung und Viera-Ohren.
- Beim Ausblenden bleiben Kopfbedeckung und Färbungen erhalten. Beim Einblenden erscheint dieselbe Ausrüstung wieder.
- Projektionsplatten werden in geeigneten Gebieten automatisch abgerufen und für jeden Charakter getrennt gespeichert. Danach bleiben sie auch nach Gebietswechseln und Neustarts verfügbar. Der letzte Abrufzeitpunkt wird angezeigt.
- Die Auswahl für Gesichtsaccessoires bietet jetzt nur „Alle“ und „Favoriten“.

### v0.0.0.53

- Ein Fehler wurde behoben, durch den ein angehefteter Charakter nach einem Jobwechsel wiederholt neu geladen werden konnte.

### v0.0.0.52

- Die Ausrüstungsauswahl ist übersichtlicher: größere Symbole, klarere Namen, Modellnummern und Gegenstandsstufen sowie ein korrekt ausgerichteter roter Auswahlhintergrund.
- Ausrüstung ist nach Modellnummer sortiert. Zur Auswahl stehen „Alle“, „Mode“ und „Favoriten“. „Mode“ enthält Ausrüstung mit Ausrüstungsstufe 1 und Gegenstandsstufe 1.
- Die Akteurdetails sind übersichtlicher. Informationen zur Charaktererstellung sind leichter zu finden, weitere Details lassen sich einklappen. Kampf-NPC-IDs (BNpcBase) werden ebenfalls angezeigt.
- Beide Färbekanäle von Rüstung, Accessoires sowie Haupt- und Nebenhandwaffen lassen sich in der Akteurliste frei einfärben. Änderungen sind sofort sichtbar. Rechtsklick entfernt die Färbung.
- Metallisch lässt sich auf ON oder OFF stellen. Farben und Glanz orientieren sich an den metallischen Farbstoffen des Spiels. Freie Farben und die Quellausrüstung von Massen-Outfits werden unterstützt.
- Die Versionshinweise sind kürzer und verständlicher.

## Français

### v0.0.0.62

- Pour les Ao Ra, l’option « Écailles » est désormais disponible dans l’onglet « Couleurs / Détails » de « Création de personnage ». Vous pouvez recolorer en une seule fois les écailles du visage, du corps, des cornes et de la queue.
- Activez « Reflets » pour appliquer une deuxième couleur aux zones les plus claires des écailles.
- Le bouton « Réinitialiser uniquement les couleurs des écailles » rétablit les couleurs d’origine des écailles sans modifier les autres réglages.

### v0.0.0.61

- Dans la liste des acteurs, vous pouvez désormais réinitialiser séparément les modifications apportées à la création de personnage et à l’équipement.
- Le bouton « Tout réinitialiser » annule toutes les modifications apportées à l’acteur sélectionné et le désépingle.
- Correction d’un problème qui conservait parfois après réinitialisation l’apparence ou l’équipement appliqués à votre personnage via la recherche de modèles.
- Correction d’un problème qui conservait les couleurs libres des cheveux, de la peau, des yeux et d’autres traits après la réinitialisation de l’apparence de votre personnage.

### v0.0.0.60

- Nous avons revu la présentation et les commandes de l’écran de création de personnage.
- Vous pouvez activer « Plage étendue » séparément pour la taille et la poitrine de chaque acteur.
- L’aperçu 3D de la recherche de modèles est plus fluide. Le rendu et la rotation à la souris ont été améliorés. Selon le modèle, vous pouvez voir la pose d’attente ou le visage en gros plan.
- Correction des filtres et du nombre de résultats dans la liste des acteurs.
- Correction d’un problème qui laissait visibles les armes modifiées ou épinglées et leurs teintures après un changement de job.

### v0.0.0.59

- Correction d’un problème qui conservait le reflet métallique d’une teinture copiée après la désactivation de l’effet métallique. La couleur choisie est désormais conservée et l’objet retrouve son fini sans teinture.
- Deux options distinctes permettent désormais de rétablir la couleur et le fini de la teinture ou de retrouver la couleur d’origine de l’équipement sans teinture.
- Dans l’éditeur de personnage, vous pouvez désormais copier et coller des codes HEX dans le sélecteur de couleur libre pour la peau, les cheveux et les autres couleurs.
- Correction d’un problème qui rétablissait parfois la tenue par défaut des mascottes lors du passage en pose de groupe, même si une autre tenue était épinglée.

### v0.0.0.58

- Correction d’un problème qui réaffichait les armes du job précédent après un changement de zone, lorsque le joueur avait retiré l’épingle de son personnage puis changé de job.

### v0.0.0.57

- Correction de la réapparition des couvre-chefs masqués des personnages joueurs après un changement de zone.
- Correction d’un double affichage de l’apparence épinglée lors du changement de mascotte. L’épingle est désormais appliquée à l’apparition de la nouvelle mascotte.

### v0.0.0.56

- L’épinglage des acteurs modifiés couvre désormais toutes les zones. Après avoir retiré toutes les épingles, vous pouvez réépingler l’équipement et la personnalisation des PNJ modifiés dans une autre zone pendant la même session.
- L’équipement épinglé est réappliqué plus rapidement lorsque les PNJ réapparaissent.
- Les armes des personnages joueurs restent épinglées uniquement pour le job utilisé lors de l’enregistrement. Pour épingler à nouveau les armes d’une ancienne apparence, réépinglez-la avec le job voulu.
- Correction d’un problème de restauration de votre personnage après lui avoir appliqué une apparence de PNJ. Les armes suivent désormais le changement de job. Si l’apparence n’est pas épinglée, un changement de job ou d’équipement rétablit aussi les réglages du jeu pour la visibilité du couvre-chef et les accessoires de visage.
- Dans la personnalisation, « Réinitialiser » fonctionne aussi après avoir sélectionné ou épinglé un autre acteur.
- Correction de la disparition, lors du collage d’un équipement, des PNJ placés sur un chocobo compagnon avec BuddyRider.

### v0.0.0.55

- Ajout de la personnalisation des acteurs de catégorie Human, organisée en Corps, Visage, Cheveux, et Couleurs et détails. Les visages et coiffures se choisissent à partir d'images. Les modifications sont appliquées pendant l'édition.
- Le sexe se choisit à l'aide d'icônes. Les types de corps proposés dépendent de la race, de l'ethnie et du sexe. Les couleurs peuvent être choisies dans la palette du jeu ou librement.
- La personnalisation et l'équipement peuvent être copiés et collés séparément entre personnages joueurs et PNJ de catégorie Human. Les demi-humains et les monstres ne sont pas pris en charge.
- Ajout des commandes Copier et Coller à la liste source des tenues en lot. Coller met à jour la source ; l'application aux acteurs utilise la commande habituelle. Les tenues en lot n'incluent pas les armes.
- Ajout de boutons pour copier l'équipement et la personnalisation des modèles Human dans la recherche de modèles. Les commandes Appliquer à soi et Appliquer à la cible sont placées en haut des détails.
- Ajout d'un tri par proximité avec votre personnage dans la liste des acteurs et d'un repère pour la cible actuelle du jeu.
- Un marqueur avec le nom apparaît au-dessus de l'acteur sélectionné dans la liste. Sa position suit le modèle affiché et la caméra ; il est masqué lorsqu'il est hors écran.
- Allègement de l'affichage de la liste des acteurs et de la vérification des épingles.
- Les épingles sont enregistrées séparément pour chaque personnage joueur connecté. Amélioration de leur conservation lors d'un changement de personnage, d'une reconnexion ou d'un redémarrage du jeu.
- Amélioration de la conservation et de la réapplication des épingles pour les mascottes transformées en PNJ par d'autres plugins et les PNJ affichés sur des montures ou des chocobos compagnons.
- L'équipement, les teintures et la personnalisation sont automatiquement partagés entre différents identifiants internes d'un même groupe de PNJ de catégorie Human lorsque leurs noms et apparences d'origine dans les données du jeu correspondent. Les épingles existantes sont incluses.
- Retirer l'épingle d'un membre arrête le partage pour tout le groupe de PNJ. Les autres épingles individuelles sont conservées, ainsi que l'état d'arrêt du partage.
- Correction de problèmes où la modification de la taille, du tour de poitrine ou de valeurs similaires retirait l'équipement, faisait disparaître le personnage ou rétablissait son apparence de PNJ d'origine. Réduction des rechargements inutiles et du scintillement.
- Lors d'un changement de sexe, si le même modèle de visage n'est pas disponible, le visage passe au type 1 du nouveau sexe.

### Conseils d'utilisation

- Le copier-coller de la personnalisation et de l'équipement s'utilise au sein du plugin. L'équipement copié depuis les tenues en lot n'inclut pas les armes.
- Si une épingle de mascotte enregistrée avec une ancienne version n'est pas conservée, épinglez à nouveau la mascotte actuellement affichée.

### v0.0.0.54

- Amélioration du maintien et de la réapplication des équipements épinglés lors des changements de zone et de la réapparition des PNJ.
- Ajout de réglages pour afficher le couvre-chef, ajuster la visière et afficher les oreilles des Viéras.
- Masquer le couvre-chef conserve désormais l’équipement et ses teintures. Le réafficher restaure la même apparence.
- Les planches mirage sont récupérées automatiquement dans les zones compatibles et enregistrées séparément pour chaque personnage. Une fois enregistrées, elles restent disponibles après un changement de zone ou un redémarrage. La date de la dernière récupération est affichée.
- Simplification de la sélection des accessoires de visage : « Tous » et « Favoris ».

### v0.0.0.53

- Correction d’un problème qui pouvait recharger le personnage en boucle lors d’un changement de job avec un acteur épinglé.

### v0.0.0.52

- La sélection d’équipement est plus lisible : icônes agrandies, noms, numéros de modèle et niveaux d’objet mieux présentés, et fond rouge de sélection bien aligné.
- L’équipement est trié par numéro de modèle. Choisissez « Tous », « Mode » ou « Favoris ». « Mode » regroupe les équipements de niveau requis 1 et de niveau d’objet 1.
- Les détails des acteurs sont plus clairs. Les informations de création du personnage sont plus faciles à trouver, les détails supplémentaires peuvent être repliés, et les identifiants des PNJ de combat (BNpcBase) sont affichés.
- Choisissez librement les couleurs des deux canaux de teinture des armures, accessoires et armes principales et secondaires dans la liste des acteurs. Les changements sont visibles pendant la modification. Le clic droit retire la teinture.
- Ajout des options métalliques ON et OFF. Les couleurs et la brillance s’appuient sur les teintures métalliques du jeu, avec prise en charge des couleurs libres et de la source de tenue en lot.
- Les Notes de version sont plus courtes et plus claires.
