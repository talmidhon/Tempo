# טמפו

תוכנה קטנה ל-Windows שמנקה קבצי Temp וקבצים זמניים מיותרים, בלחיצה אחת, בממשק עברי נקי.

## יכולות

- ניקוי תיקיות Temp, עם הצגת הגודל שיתפנה
- ניקוי רחב לפי קטגוריות (כולל דפדפנים), עם סיכום מה פונה ומה דולג
- ניקוי אוטומטי בהדלקת המחשב, בשקט וללא חלון
- ממשק בעברית מימין לשמאל, בסגנון Windows 11

## הורדה

את `Tempo_Setup.exe` מורידים מעמוד ה-[Releases](../../releases/latest) ומריצים. נדרשת הרשאת מנהל, ו-Windows 10 (2004) ומעלה, 64 סיביות.

## בנייה מהמקור

```powershell
dotnet publish Tempo.csproj -c Release -r win-x64 --self-contained -o publish
ISCC /DAppVersion=1.0.1 installer.iss
```

דרוש .NET 10 SDK, ו-Inno Setup ליצירת קובץ ההתקנה.

פותח על ידי talmidhon.
