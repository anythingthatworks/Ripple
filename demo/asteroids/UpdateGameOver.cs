// The game is over when the last life is lost, and over no more when a restart brings lives back.
void UpdateGameOver(int Lives)
{
    GameOver = Lives <= 0;
}
