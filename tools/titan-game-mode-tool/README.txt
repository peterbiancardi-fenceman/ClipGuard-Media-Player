TITAN Game Mode Tool 1.0.0  (part of ClipGuard Media Player, GPL v3)

THIS IS A FIRST VERSION THAT STILL NEEDS TESTERS.
The commands it sends were tested on an XGIMI TITAN with firmware V1.3.38 from inside ClipGuard Media Player.
This standalone program itself has not been run against a projector yet.

What it does
  Game mode on the XGIMI TITAN gives full 4:4:4 colour detail, but it has its own picture settings.
  This tool copies your normal picture settings into Game mode, turns Original frame rate (24p) on
  in Game mode, and can put the Game mode picture back the way it was.

Before you start
  - The PC and the projector are on the same network.
  - ADB debugging is switched on on the projector.
  - You know the projector's network address.

Use
  Start "TITAN Game Mode Tool.exe" and follow the yellow box "WHAT TO DO NOW":
  1. Type the projector's address, press Connect.
  2. Turn Game mode OFF with the remote. The tool reads your picture settings.
  3. Turn Game mode ON with the remote.
  4. Press "Copy my picture settings into Game mode".
  If no film was playing during the copy: start one, then press "Original frame rate (24p) in Game mode".

  After the copy the tool reads every setting back from the projector and tells you if one did not take.

To go back
  With Game mode on, press "Put Game mode back to stock".
  The tool kept the Game mode picture's own values before it changed anything (GameModeTool.ini).
  Keep that file with the program.

Files
  GameModeTool.ini      the address and the kept values (made on first use)
  GameModeTool-log.txt  everything the tool sent and what the projector answered (made on first use)
  adb.exe + 2 dll       Android's own connection program (see adb-NOTICE.txt)
  LICENSE.txt           GPL v3. Source: tools/titan-game-mode-tool/GameModeTool.cs in the ClipGuard-Media-Player repository

If something goes wrong, send GameModeTool-log.txt.
