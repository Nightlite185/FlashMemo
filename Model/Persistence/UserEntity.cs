namespace FlashMemo.Model.Persistence
{
    public class UserEntity: IEntity
    {
        public long Id { get; set; }
        public string Name { get; set; } = null!;
        public DateTime Created { get; set; }
        public UserOptions Options { get; set; } = null!;
        public ICollection<Deck> Decks { get; set; } = null!;
        public ICollection<DeckOptionsEntity> DeckOptionPresets { get; set; } = null!;
        public ICollection<Tag> Tags { get; set; } = null!;
        public ICollection<CardLog> CardLogs { get; set; } = null!;
        
        public static UserEntity Create(string name)
        {
            return new()
            {
                Created = DateTime.Now,
                Name = name,
                Options = UserOptions.CreateDefault()
            };
        }
    }
}