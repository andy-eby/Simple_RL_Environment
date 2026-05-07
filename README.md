# Simple RL Environment (Chick Simulation)

This project is a Unity-based Reinforcement Learning environment using [Unity ML-Agents](https://github.com/Unity-Technologies/mlagents). In this simulation, an AI agent representing a baby chick learns to survive by finding food, staying close to its "mother hen," and avoiding predators. 

It provides an end-to-end pipeline from defining the Unity environment & behavior to training the agent via Python, and finally analyzing the learning curves and generation statistics.

## Project Structure

- **Assets/**: Unity project files, including scripts, prefabs, materials, and models.
- **Builds/**: Pre-built Unity executables (`Simple_RL_Environment.exe`) for running the environment without opening the Unity Editor.
- **config/**: Configuration files for ML-Agents containing hyperparameters (`chick_sim_trainer.yaml`). Includes settings for PPO, curriculum learning, and curiosity to encourage the agent to break out of the "mom huddle".
- **python/**: Helper scripts for launching training and analyzing results.
    - `train.py`: A wrapper script to launch ML-Agents training.
    - `analyze_training.py`: Extracts metrics and outputs plots of the agent's progress.
    - `requirements.txt`: Python package dependencies.
- **results/**: Output directory where ML-Agents writes TensorBoard events, checkpoints, and custom CSV statistics.

## Requirements

- Python 3.9 or higher (recommended)
- A virtual environment (optional but recommended)

To install the required Python packages (including `mlagents`, `pandas`, `matplotlib`, and `tensorboard`), run:

```bash
pip install -r python/requirements.txt
```

## Usage

### 1. Training the Agent

Training is managed via the `python/train.py` script, which wraps `mlagents-learn` and automatically connects to the pre-built Unity environment executable. 

Basic run (auto-generates a unique `run-id`):
```bash
python python/train.py
```

Run with a specific name:
```bash
python python/train.py --run-id chick_sim_01
```

Speed up data collection by running multiple parallel environment instances:
```bash
python python/train.py --run-id chick_sim_01 --num-envs 4
```

Resume a previous training run:
```bash
python python/train.py --run-id chick_sim_01 --resume
```

Force overwrite an existing run:
```bash
python python/train.py --run-id chick_sim_01 --force
```

### 2. Inference Mode (Watching the Agent)

If you want to observe a trained model without training it further, you can use the inference mode:

```bash
python python/train.py --run-id chick_sim_01 --inference
```

### 3. Analyzing Training Data

The project features a custom plotting script that pairs ML-Agents' default TensorBoard outputs with custom procedural `generation_stats.csv` data exported by the Unity app. 

To plot purely from the custom CSV statistics:
```bash
python python/analyze_training.py
```

To overlay the ML-agents TensorBoard reward curve on the custom plots, provide the `run-id`:
```bash
python python/analyze_training.py --run-id chick_sim_01
```

Generated plots (such as fitness curves, survival rate, and foraging efficiency) are saved in the `python/plots/<timestamp>/` directory.

## Configuration

The training hyperparameters and Curriculum Learning strategy reside in `config/chick_sim_trainer.yaml`. By default, this uses the **PPO (Proximal Policy Optimization)** algorithm coupled with Intrinsic Curiosity to help the chick successfully explore the environment. Adjust parameters like `learning_rate`, `batch_size`, and curriculum lessons in this file to experiment with the agent's learning process.
