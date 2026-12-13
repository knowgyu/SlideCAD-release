# SlideCAD

[Windows x64 다운로드](https://github.com/knowgyu/SlideCAD-release/releases/latest/download/SlideCAD-win-x64.zip) · [릴리즈와 SHA-256](https://github.com/knowgyu/SlideCAD-release/releases/latest)

PowerPoint에서 도형을 선택하면 **치수와 간격**이 보이고, 글자를 선택하면 **문서에 쓰인 글꼴과 색**을 바로 고를 수 있습니다.

![SlideCAD 사용 예시 — 두 도형 사이의 1.20 cm를 더블클릭하거나 선택한 글자 옆 손잡이에서 글자색을 고릅니다.](docs/assets/overview.svg)

- **치수 수정** — 크기·위치·간격 숫자를 더블클릭하고 값을 입력하세요. `Enter`로 적용하고 `Esc`로 취소합니다.
- **자리 교환** — 회전하지 않은 도형 두 개를 선택하고 오른쪽 위 손잡이에 마우스를 올린 뒤 `⇄`를 누르세요.
- **서식 변경** — 손잡이에서 글꼴·크기·색을 선택하세요. 글자 일부를 선택하면 그 범위에만 적용됩니다.

`Ctrl+Z` 한 번으로 변경을 되돌릴 수 있습니다. PowerPoint에서 직접 바꾼 서식은 저장 후 목록에 반영됩니다.

<details>
<summary>치수와 서식이 적용되는 기준</summary>

- 도형 하나는 크기와 위치를 표시합니다. 원은 지름, 선은 길이로 표시하며 크기를 바꿀 때는 왼쪽 위를 고정합니다.
- 한 줄로 놓인 도형 2~20개의 간격이 모두 같으면 한 곳을 고쳐 전체를 조절합니다. 간격이 다르면 고른 곳만 바뀝니다.
- 이 슬라이드와 이 문서의 목록은 마지막 저장 파일을 기준으로 합니다. SlideCAD에서 직접 지정한 값은 저장 전에도 이 슬라이드 목록에 더합니다.

</details>

<details>
<summary>설치와 자동 시작 설정</summary>

Windows x64와 데스크톱 PowerPoint가 필요합니다. .NET 런타임은 포함되어 있습니다.

1. ZIP을 개인 폴더에 풀고 `SlideCAD.exe`를 실행하세요. 처음에는 프레젠테이션 사본에서 사용해 보세요.
2. 첫 실행 시 현재 사용자의 Windows 시작 프로그램에 등록됩니다. 이후 PowerPoint가 열리면 자동으로 연결됩니다.
3. 트레이 아이콘을 클릭하면 일시 정지하거나 다시 켤 수 있습니다. 자동 실행은 우클릭 메뉴의 **Windows 시작 시 실행**에서 끌 수 있습니다.
4. 제거하려면 자동 실행을 끄고 **끝내기**를 누른 다음 압축을 푼 폴더를 삭제하세요.

사용 기록과 최근 적용한 서식은 `%LOCALAPPDATA%\SlideCAD`에 저장됩니다. 문서 내용은 외부로 전송하지 않습니다.

</details>

<details>
<summary>소스에서 빌드</summary>

Windows와 .NET 10 SDK가 필요합니다. Office PIA가 설치되어 있지 않으면 컴파일용 참조를 NuGet에서 받습니다.

~~~powershell
dotnet build SlideCAD.slnx -c Release -warnaserror
./publish.ps1
~~~

배포 파일은 `out/SlideCAD-win-x64.zip`과 `out/SlideCAD-win-x64.zip.sha256`입니다.

</details>
