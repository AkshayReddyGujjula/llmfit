<p align="center"><img src="images/logo.png" width="96" alt="LLMfit For Windows logo"></p>

<h1 align="center">LLMfit For Windows</h1>

<p align="center">See which AI models your PC can run, before you download one.</p>

<p align="center"><b><a href="https://github.com/AkshayReddyGujjula/llmfit/releases/latest">Download the community edition</a></b></p>

![The Models page: this PC's hardware, how many models fit it, and the top picks](images/models.png)

LLMfit For Windows looks at your processor, memory and graphics, checks more than 15,000 AI models against them, and shows which ones fit, how fast they should be and how much memory they need. It is one file, with nothing to install.

> **Community app. Not part of the llmfit project.** It is built on [llmfit](https://github.com/AlexsJones/llmfit) by Alex Jones, and every score and number comes from llmfit. If you want the command line tool, go to [his repository](https://github.com/AlexsJones/llmfit).

## Get it

1. Download `LLMfit.For.Windows.exe` from the [release page](https://github.com/AkshayReddyGujjula/llmfit/releases/latest).
2. Open it. There is nothing to install.
3. The first start takes a little longer, because the app unpacks and checks its files.

**This community edition is not signed,** so Windows may show "Windows protected your PC". Choose **More info**, then **Run anyway**. The release page has a SHA-256 checksum, so you can check your download first. You can also [build the app yourself](../llmfit-windows/README.md).

It needs 64-bit Windows 10 or 11. It has been tested on laptops and a desktop PC with Windows 11, and on virtual PCs with Windows 11 and Windows 10 (version 22H2). Laptops with a Snapdragon processor have not been tested yet.

## What it can do

**Find a model for a purpose.** Choose coding, reasoning, chat, images or search, and see the best picks for your PC.

![The top picks for coding, in dark colours](images/coding-dark.png)

**See why a model fits.** Memory, estimated speed, the best quantization and the score behind it.

![The page of one model, with its memory, speed and score](images/model.png)

**Compare two models** side by side.

![Two models compared: score, speed, memory and context](images/compare.png)

**Plan the hardware** a model needs, also for a PC you do not have yet.

![The hardware one model needs: minimum and recommended](images/plan.png)

It can also search Hugging Face, download a model, run it with llama.cpp, measure its real speed and refresh the model list. Speeds are llmfit's estimates until you run a benchmark.

## Something wrong, or an idea?

[Open an issue](https://github.com/AkshayReddyGujjula/llmfit/issues/new/choose) here. There is one form for problems and one for ideas. Pull requests are closed for now, so please describe the change you would like in an issue.

For a problem, open **This PC** in the app, go down to **Diagnostic report (doctor)** and choose **Copy report**. Please read the report before you post it, because issues are public: it has hardware names, driver versions and memory sizes. If you do not want to post it, send it by email to [akshayreddyg07@gmail.com](mailto:akshayreddyg07@gmail.com).

Please do not post problems with this app on the llmfit project.

## For developers

How to build and test the app: [llmfit-windows/README.md](../llmfit-windows/README.md). The app is in the `llmfit-windows` folder. The rest of this repository is a copy of llmfit by Alex Jones, with its own [README](../README.md) and one fix that is now part of his project.

## Licence

MIT, see [LICENSE](../LICENSE). llmfit is by Alex Jones. The app includes his official llmfit 1.1.24 release, unchanged.
